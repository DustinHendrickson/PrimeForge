using System.Globalization;
using System.Text;

namespace PrimeForge;

public class SidecarService : ISidecarService
{
    private readonly IReadingService _reading;
    private readonly IQuestionAnswerer _answerer;
    private readonly IQueryService _query;
    private readonly ISemanticGraphService _graph;
    private readonly ReinforcementConfig _config;
    private readonly IClock _clock;

    /// <summary>Who the two sides of each conversation are, so the model's "you" is the user who wrote last.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string User, string Model)> _parties = new(StringComparer.Ordinal);

    public SidecarService(IReadingService reading, IQuestionAnswerer answerer, IQueryService query, ISemanticGraphService graph,
        ReinforcementConfig config, IClock clock)
    {
        _reading = reading;
        _answerer = answerer;
        _query = query;
        _graph = graph;
        _config = config;
        _clock = clock;
    }

    public Task<TurnResult> ReadUserTurnAsync(TurnRequest request) => ReadTurnAsync(request, model: false);

    public Task<TurnResult> ReadModelTurnAsync(TurnRequest request) => ReadTurnAsync(request, model: true);

    private async Task<TurnResult> ReadTurnAsync(TurnRequest request, bool model)
    {
        if (string.IsNullOrWhiteSpace(request.ConversationId))
            throw new ArgumentException("A turn needs a conversation id: both sides of a conversation are read in one discourse.", nameof(request));
        var role = model ? "llm" : "user";
        (string User, string Model) known = _parties.GetValueOrDefault(request.ConversationId, ("user", "assistant"));
        var sourceId = request.SourceId ?? (model ? known.Model : known.User);
        var addressee = request.AddresseeId ?? (model ? known.User : known.Model);
        _parties[request.ConversationId] = model ? (addressee, sourceId) : (sourceId, addressee);
        var reliability = request.Reliability ?? _config.ReliabilityFor(role);

        // Compiled in the live conversation (later turns refer back to this one), then taken a sentence at a time: each
        // statement is checked against memory as it stood just before it, each question sees what came before it.
        // "I" and "you" are named for who they are, so grounding reads HAS: {dustin, Rex}, not HAS: {I, Rex}.
        var discourse = _reading.Conversation(request.ConversationId, sourceId, addressee);
        (discourse.SpeakerName, discourse.AddresseeName) = (sourceId, addressee);
        var reading = await _reading.CompileAsync(request.Text, discourse);
        var result = new TurnResult { ConversationId = request.ConversationId, SourceId = sourceId, Role = role };
        // Facts this turn wrote for the first time: the model has the message itself, so the prompt needs only the rest
        var fresh = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sentence in reading.Sentences)
        {
            var turn = new TurnSentence
            {
                SentenceId = sentence.SentenceId,
                Text = sentence.Text,
                Mood = sentence.RgTree.Mood,
                StoryStorage = sentence.StoryStorage,
                Unread = sentence.Unread
            };
            result.Sentences.Add(turn);
            if (turn.Mood == "interrogative")
            {
                turn.Answer = await _answerer.AnswerAsync(sentence);
                turn.Action = TurnActions.Answered;
            }
            else if (turn.Mood == "declarative")
            {
                turn.Check = await _answerer.CheckAsync(sentence);
                turn.Action = Decide(turn.Check, model, request.WriteContradicted);
                if (turn.Action == TurnActions.Remembered)
                {
                    turn.Unclear = UnclearSentence.Of(sentence.Interpretation);
                    turn.Assumed = sentence.Choices.Where(c => c.Assumed)
                        .Select(c => new AssumedIdentity { Name = c.Words, As = c.TextOf(c.Chosen), EntityId = c.Chosen, SentenceId = sentence.SentenceId }).ToList();
                    var written = await _reading.WriteAsync(sentence, sourceId, reliability);
                    var texts = reading.Sentences.Select(s => s.Text).ToHashSet(StringComparer.Ordinal);
                    foreach (var edge in written.Asserted.Select(a => a.Edge).Where(e => e.Sources.All(s => s.SourceId == sourceId && texts.Contains(s.RawText))))
                        fresh.Add(edge.Id);
                }
                else if (turn.Action == TurnActions.Echoed) await StrengthenAsync(turn.Check, sourceId);
            }
        }

        result.Summary = Summarize(result.Sentences);
        if (!model) result.Context = await _query.BuildContextAsync(reading.Sentences, request.Depth, request.Threshold, request.MaxFacts);
        result.Grounding = model ? ReplyNotes(result) : PromptGrounding(result, fresh);
        return result;
    }

    /// <summary>
    /// What to do with a statement, given what memory says about it. The user is a primary source: everything they
    /// state is remembered, conflicts included (the conflict is reported, and confidence sorts it out). The model is
    /// not: a contradiction is held back, and a repeat of something known is an echo, not a second witness.
    /// </summary>
    private static string Decide(SentenceCheck check, bool model, bool writeContradicted)
    {
        if (check.Verdict == ClaimVerdicts.Empty) return TurnActions.Skipped;
        if (!model) return TurnActions.Remembered;
        return check.Verdict switch
        {
            ClaimVerdicts.Contradicted => writeContradicted ? TurnActions.Remembered : TurnActions.HeldBack,
            ClaimVerdicts.Supported => TurnActions.Echoed,
            _ => TurnActions.Remembered
        };
    }

    /// <summary>The facts an echoed statement rests on were used: their Strength rises, their Confidence does not.</summary>
    private async Task StrengthenAsync(SentenceCheck check, string sourceId)
    {
        foreach (var evidence in check.Evidence.Where(e => e.Polarity != "reported").DistinctBy(e => e.EdgeId).OrderBy(e => e.EdgeId, StringComparer.Ordinal))
        {
            await _graph.ReinforceExistingAsync(evidence.FromNodeId, evidence.Type, evidence.ToNodeId, ReinforcementSignal.SuccessfulUse,
                new EdgeSource { SourceId = sourceId, RawText = check.Sentence, Timestamp = _clock.UtcNow });
        }
    }

    private static TurnSummary Summarize(List<TurnSentence> sentences)
    {
        var checks = sentences.Where(s => s.Check != null && s.Check.Verdict != ClaimVerdicts.Empty).Select(s => s.Check!).ToList();
        var answers = sentences.Where(s => s.Answer != null).Select(s => s.Answer!).ToList();
        return new TurnSummary
        {
            Statements = checks.Count,
            Supported = checks.Count(c => c.Verdict == ClaimVerdicts.Supported),
            Contradicted = checks.Count(c => c.Verdict == ClaimVerdicts.Contradicted),
            New = checks.Count(c => c.Verdict == ClaimVerdicts.New),
            Qualified = checks.Count(c => c.Verdict is ClaimVerdicts.Possible or ClaimVerdicts.Partly or ClaimVerdicts.Disputed),
            Questions = answers.Count,
            Answered = answers.Count(a => a.Verdict is not (Verdicts.Unknown or Verdicts.Depends)),
            Remembered = sentences.Count(s => s.Action == TurnActions.Remembered),
            HeldBack = sentences.Count(s => s.Action == TurnActions.HeldBack)
        };
    }

    // ------------------------------------------------------------------ text for the model

    /// <summary>The block to put in the prompt: answers, conflicts, then the facts the message calls to mind.</summary>
    private static string PromptGrounding(TurnResult result, IReadOnlySet<string> fresh)
    {
        var text = new StringBuilder();
        var answers = result.Sentences.Where(s => s.Answer != null).ToList();
        if (answers.Count > 0)
        {
            text.AppendLine("Answers from memory:");
            foreach (var s in answers) text.AppendLine($"- {s.Text} → {s.Answer!.Text}{Confidence(s.Answer.Confidence)}");
        }

        var conflicts = result.Sentences.Where(s => s.Check?.Verdict is ClaimVerdicts.Contradicted or ClaimVerdicts.Disputed).ToList();
        if (conflicts.Count > 0)
        {
            text.AppendLine("Conflicts with memory (the user may be correcting it, or mistaken):");
            foreach (var s in conflicts) text.AppendLine($"- \"{s.Text}\" {s.Check!.Text}{Confidence(s.Check.Confidence)}");
        }

        AppendUnclear(text, result);

        // Word meanings (brown is a color, a dog is something) are known to any reader: leave them out of the prompt
        var facts = result.Context?.Facts.Where(f => !fresh.Contains(f.EdgeId) && f.Sources.Any(source => source != "lexicon")).ToList() ?? new List<GroundedFact>();
        if (facts.Count > 0)
        {
            text.AppendLine("Relevant facts (confidence; sources):");
            foreach (var f in facts) text.AppendLine($"- {f.Line}{(f.When != null ? $" [{f.When}]" : string.Empty)} ({f.Confidence.ToString("0.00", CultureInfo.InvariantCulture)}; {string.Join(", ", f.Sources)})");
        }
        return Block(text);
    }

    private static void AppendUnclear(StringBuilder text, TurnResult result)
    {
        var unclear = result.Sentences.Where(s => s.Unclear != null).ToList();
        if (unclear.Count == 0) return;
        text.AppendLine("Can be read more than one way (assume neither; ask if it matters):");
        foreach (var s in unclear)
        {
            text.AppendLine(s.Unclear!.TooMany ? $"- \"{s.Text}\": too many readings to list"
                : $"- \"{s.Text}\": {string.Join("; ", s.Unclear.Choices.Select(c => $"“{c.Words}”: {string.Join(" or ", c.Options.Select(o => o.Text))}?"))}");
        }
    }

    /// <summary>What memory disagrees with in the reply: to show next to it, or to send back for a correction.</summary>
    private static string ReplyNotes(TurnResult result)
    {
        var text = new StringBuilder();
        var contradicted = result.Sentences.Where(s => s.Check?.Verdict == ClaimVerdicts.Contradicted).ToList();
        if (contradicted.Count > 0)
        {
            text.AppendLine("Contradicted by memory:");
            foreach (var s in contradicted)
            {
                var done = s.Action == TurnActions.HeldBack ? "held back" : "remembered anyway";
                text.AppendLine($"- \"{s.Text}\" {s.Check!.Text}{Confidence(s.Check.Confidence)} [{done}]");
            }
        }
        var disputed = result.Sentences.Where(s => s.Check?.Verdict == ClaimVerdicts.Disputed).ToList();
        if (disputed.Count > 0)
        {
            text.AppendLine("Memory is split on:");
            foreach (var s in disputed) text.AppendLine($"- \"{s.Text}\" {s.Check!.Text}");
        }
        AppendUnclear(text, result);
        return Block(text);
    }

    private static string Confidence(double confidence) =>
        confidence > 0 ? $" ({confidence.ToString("0.00", CultureInfo.InvariantCulture)})" : string.Empty;

    private static string Block(StringBuilder text) =>
        text.Length == 0 ? string.Empty : "PrimeForge memory\n" + text.ToString().TrimEnd('\r', '\n').Replace("\r\n", "\n");
}

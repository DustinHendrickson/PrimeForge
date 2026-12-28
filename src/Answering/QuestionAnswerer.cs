namespace PrimeForge;

/// <summary>
/// Answers questions from the reinforced graph, deterministically and with the reasoning shown.
///
/// A question compiles like any sentence, but its facts are wrapped in QUESTION(...). Each such fact becomes a goal:
///   - nouns the question itself introduces ("a dog", "Dustin's hair" not yet known) and wh-placeholders
///     (who → someone, what → something, where → place) are unknowns; everything else is a known node;
///   - a verb relation pointing at its own story ("Did Rex eat?", "Can dogs swim?") becomes a story goal:
///     a stored story with that event, those roles and compatible operators.
/// Goals are solved against asserted edges only (an edge with no source is an association, not evidence), with three
/// inference rules, each recorded on the evidence it produced:
///   - subsumption: X IS dog, dog KIND animal → X IS animal; a kind denied higher up is denied below;
///   - inheritance: what holds of a kind holds of its members, and the most specific level with any evidence decides,
///     so "Penguins cannot fly" overrides "Birds can fly" for Pingu (instance beats kind, kind beats superkind);
///   - containment: in the garden, and the garden is in the city → in the city.
/// Operators decide polarity: NOT answers no, MAYBE maybe, SOME / MANY / FEW partly; THINK / SAY / IF / WANT /
/// QUESTION are someone's report or a hypothesis, shown as context but never deciding.
/// Weak evidence (leaning on an edge below ReinforcementConfig.DecidingReliability, such as an LLM restating itself)
/// is set aside while anything stronger bears on the goal at any level, and returned as context ruled "outweighed".
/// </summary>
public class QuestionAnswerer : IQuestionAnswerer
{
    private readonly IReadingService _reading;
    private readonly DiscourseStore _discourses;
    private readonly ISemanticEdgeRepository _repository;
    private readonly ISemanticGraphService _graph;
    private readonly IClock _clock;
    private readonly ReinforcementConfig _config;
    private readonly InterpretationStore _interpretations;
    private readonly IReinforcementEngine _engine;

    public QuestionAnswerer(IReadingService reading, DiscourseStore discourses, ISemanticEdgeRepository repository,
        ISemanticGraphService graph, IClock clock, ReinforcementConfig config, InterpretationStore? interpretations = null, IReinforcementEngine? engine = null)
    {
        _engine = engine ?? new ReinforcementEngine(config, clock);
        _interpretations = interpretations ?? new InterpretationStore();
        _reading = reading;
        _discourses = discourses;
        _repository = repository;
        _graph = graph;
        _clock = clock;
        _config = config;
    }

    public async Task<AskResult> AskAsync(AskRequest request)
    {
        var discourse = Snapshot(request.ConversationId, request.SpeakerId, request.AddresseeId, "ask");
        var result = new AskResult();
        foreach (var sentence in (await _reading.CompileAsync(request.Question, discourse)).Sentences.Where(s => s.RgTree.Mood == "interrogative"))
        {
            var answer = await AnswerAsync(sentence, request.KnownAsOf);
            if (request.Reinforce && request.KnownAsOf == null) await ReinforceAsync(answer, request.SourceId);
            result.Answers.Add(answer);
        }
        return result;
    }

    public async Task<CheckResult> CheckAsync(CheckRequest request)
    {
        // Every sentence is compiled (so later pronouns resolve), but only statements assert anything
        var discourse = Snapshot(request.ConversationId, request.SpeakerId, request.AddresseeId, "check");
        var result = new CheckResult();
        foreach (var sentence in (await _reading.CompileAsync(request.Text, discourse)).Sentences.Where(s => s.RgTree.Mood == "declarative"))
            result.Sentences.Add(await CheckAsync(sentence));
        return result;
    }

    /// <summary>
    /// A question that can itself be read more than one way ("Is she tired?") is answered each way. One answer for all of
    /// them is the answer; otherwise it says what it depends on.
    /// </summary>
    public Task<Answer> AnswerAsync(SentenceReading question) => AnswerAsync(question, null);

    /// <param name="asOf">Answer from what had been read by then, as it would have been answered at that moment.</param>
    private async Task<Answer> AnswerAsync(SentenceReading question, DateTime? asOf)
    {
        if (question.Interpretation is not { } own) return await AnswerFromMemoryAsync(question, question.Result, new Dictionary<string, string>(), asOf);
        var answers = new List<(string If, Answer Answer)>();
        foreach (var variant in own.Variants) answers.Add((own.Describe(variant), await AnswerFromMemoryAsync(question, variant.Result, Meant(own, variant), asOf)));
        if (!own.TooMany && SameAnswer(answers)) return answers[0].Answer;
        return Depends(answers[0].Answer, answers.SelectMany(a => a.Answer.Readings.Count > 0
            ? a.Answer.Readings.Select(r => new AnswerReading { If = $"{a.If}, and {r.If}", Verdict = r.Verdict, Text = r.Text, InterpretationId = r.InterpretationId, Sentence = r.Sentence })
            : new[] { ReadingOf(a.If, a.Answer) }).ToList());
    }

    /// <summary>
    /// What is settled answers first. Only when that says nothing are the open sentences asked: what would each reading
    /// answer? If all agree, that is the answer whichever was meant.
    /// </summary>
    /// <param name="meant">What the question itself takes open words to mean, by the choice that first asked it.</param>
    private async Task<Answer> AnswerFromMemoryAsync(SentenceReading question, SemanticResult reading, IReadOnlyDictionary<string, string> meant, DateTime? asOf)
    {
        var open = _interpretations.Open().Where(i => asOf == null || i.RecordedAt <= asOf).ToList();
        var memory = asOf is { } then ? new MemoryAsOf(_repository, then, _engine) : (IFactReader)_repository;
        var settled = await new Session(Suppose(memory, open, meant), _config.DecidingReliability).AnswerAsync(question, reading);
        if (settled.Verdict != Verdicts.Unknown) return settled;

        var asked = reading.Triples.SelectMany(t => new[] { t.ResolvedSubjectId, t.ResolvedObjectId }).Where(id => !IsStory(id)).ToHashSet(StringComparer.Ordinal);
        var readings = new List<AnswerReading>();
        var weighed = new HashSet<string>(meant.Keys, StringComparer.Ordinal);
        foreach (var item in open)
        {
            var possible = item.Possible.Where(v => Agrees(Meant(item, v), meant)).ToList();
            // Sentences that go with the same choice ("the same Dustin") are weighed together, once
            if (possible.Count < 2 || Meant(item, possible[0]).Keys.All(weighed.Contains)) continue;
            if (!possible.Select(v => Meant(item, v)).SelectMany(m => open.SelectMany(o => o.Possible.Where(v => Agrees(Meant(o, v), m) && Meant(o, v).Keys.Any(m.ContainsKey)))).SelectMany(v => v.Facts)
                .Any(f => asked.Contains(f.ResolvedSubjectId) || asked.Contains(f.ResolvedObjectId))) continue;
            var answers = new List<(string If, Answer Answer)>();
            foreach (var variant in possible)
            {
                var both = new Dictionary<string, string>(meant);
                foreach (var (choice, option) in Meant(item, variant)) both[choice] = option;
                answers.Add((item.Describe(variant), await new Session(Suppose(memory, open, both), _config.DecidingReliability).AnswerAsync(question, reading)));
            }
            // A reading that decides nothing can still have something to say: "only reported: Anna says..."
            if (answers.All(a => a.Answer.Verdict == Verdicts.Unknown && a.Answer.Context.Count <= settled.Context.Count)) continue;
            weighed.UnionWith(Meant(item, possible[0]).Keys);
            if (!item.TooMany && SameAnswer(answers)) return answers[0].Answer;
            readings.AddRange(answers.Select(a =>
            {
                var one = ReadingOf(a.If, a.Answer);
                (one.InterpretationId, one.Sentence) = (item.Id, item.Sentence);
                return one;
            }));
        }
        return readings.Count == 0 ? settled : Depends(settled, readings);
    }

    /// <summary>Memory as it would be if the open words meant this: every sentence that leaves only one reading of is taken that way.</summary>
    private IFactReader Suppose(IFactReader memory, IReadOnlyList<Interpretation> open, IReadOnlyDictionary<string, string> meant)
    {
        if (meant.Count == 0) return memory;
        foreach (var item in open)
        {
            var possible = item.Possible.Where(v => Agrees(Meant(item, v), meant)).ToList();
            if (possible.Count == 1 && Meant(item, possible[0]).Keys.Any(meant.ContainsKey)) memory = new ReadingOverlay(memory, item, possible[0]);
        }
        return memory;
    }

    /// <summary>What a reading takes each open word to mean, by the choice that first asked it: the "he" of three sentences is one question.</summary>
    private Dictionary<string, string> Meant(Interpretation item, SentenceVariant variant)
    {
        var meant = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var choice in item.Choices.Where(c => c.Status == ChoiceStatuses.Open && variant.Selection.ContainsKey(c.Id)))
        {
            var (first, key) = (choice, $"{item.Id}|{choice.Id}");
            for (var steps = 0; steps < 100 && first.Follows is { } before; steps++)
            {
                var at = before.IndexOf('|');
                if (_interpretations.Find(before[..at])?.Choices.FirstOrDefault(c => c.Id == before[(at + 1)..]) is not { } earlier) break;
                (first, key) = (earlier, before);
            }
            meant[key] = variant.Selection[choice.Id];
        }
        return meant;
    }

    private static bool Agrees(IReadOnlyDictionary<string, string> one, IReadOnlyDictionary<string, string> other) =>
        one.All(m => !other.TryGetValue(m.Key, out var option) || option == m.Value);

    private static bool SameAnswer(List<(string If, Answer Answer)> answers) => answers
        .Select(a => $"{a.Answer.Verdict}|{string.Join(",", a.Answer.Context.Select(c => c.Line))}|{a.Answer.Count}|{string.Join(",", a.Answer.Items.Select(i => i.NodeId).OrderBy(i => i, StringComparer.Ordinal))}|{string.Join(";", a.Answer.Readings.Select(r => r.If + r.Verdict))}")
        .Distinct().Count() == 1;

    private static AnswerReading ReadingOf(string condition, Answer answer) => new()
    {
        If = condition, Verdict = answer.Verdict,
        // "Unknown; only reported: ..." → what was reported; a plain yes or no needs no more than the word here
        Text = answer.Verdict == Verdicts.Answered ? answer.Text
            : answer.Verdict == Verdicts.Unknown && answer.Text.StartsWith("Unknown; ", StringComparison.Ordinal) ? answer.Text["Unknown; ".Length..].TrimEnd('.')
            : answer.Verdict
    };

    /// <summary>Readings that all leave the question open still answer "unknown": there is nothing to depend on but what was reported.</summary>
    private static Answer Depends(Answer like, List<AnswerReading> readings) => new()
    {
        Question = like.Question, SentenceId = like.SentenceId, WhWord = like.WhWord, Goals = like.Goals, Context = like.Context,
        Verdict = readings.All(r => r.Verdict == Verdicts.Unknown) ? Verdicts.Unknown : Verdicts.Depends, Readings = readings,
        Text = $"{(readings.All(r => r.Verdict == Verdicts.Unknown) ? "Unknown" : "Depends")}: "
            + string.Join("; ", readings.Select(r => $"{r.Text} if {r.If}"))
            + string.Concat(readings.Select(r => r.Sentence).Where(s => s.Length > 0).Distinct().Select(s => $" (in \"{s}\")"))
    };

    /// <summary>
    /// An unclear statement is contradicted, or already known, only if it is so however it was meant. Otherwise what every
    /// reading says is checked, and the rest is new.
    /// </summary>
    public async Task<SentenceCheck> CheckAsync(SentenceReading statement)
    {
        Task<SentenceCheck> Check(SemanticResult result) => new Session(_repository, _config.DecidingReliability).CheckAsync(statement, result);
        if (statement.Interpretation is not { } open) return await Check(statement.Result);
        if (!open.TooMany)
        {
            var checks = new List<SentenceCheck>();
            foreach (var variant in open.Variants) checks.Add(await Check(variant.Result));
            if (checks[0].Verdict != ClaimVerdicts.New && checks.All(c => c.Verdict == checks[0].Verdict)) return checks[0];
        }
        var settled = await Check(statement.Settled);
        if (settled.Verdict is ClaimVerdicts.Contradicted or ClaimVerdicts.Disputed) return settled;
        var added = settled.Claims.Where(c => c.Verdict == ClaimVerdicts.New).Select(c => c.Claim).ToList();
        (settled.Verdict, settled.Confidence) = (ClaimVerdicts.New, 0);
        settled.Text = added.Count > 0 ? $"New: {string.Join("; ", added)}" : "New: it can be read more than one way.";
        return settled;
    }

    /// <summary>A copy of the conversation to read in: pronouns resolve as they would there, and the conversation is untouched.</summary>
    private DiscourseContext Snapshot(string? conversationId, string? speakerId, string? addresseeId, string fallbackId)
    {
        var live = conversationId == null ? null : _discourses.Find(conversationId);
        var discourse = live?.Snapshot() ?? new DiscourseContext(conversationId ?? fallbackId);
        if (speakerId != null) discourse.SpeakerId = speakerId;
        if (addresseeId != null) discourse.AddresseeId = addresseeId;
        return discourse;
    }

    /// <summary>Retrieval strengthens what was retrieved: SuccessfulUse on every edge that decided the answer.</summary>
    private async Task ReinforceAsync(Answer answer, string sourceId)
    {
        var used = answer.Evidence.Concat(answer.Items.SelectMany(i => i.Evidence))
            .Where(e => e.Polarity != "reported")
            .DistinctBy(e => e.EdgeId)
            .OrderBy(e => e.EdgeId, StringComparer.Ordinal);
        foreach (var evidence in used)
        {
            await _graph.ReinforceExistingAsync(evidence.FromNodeId, evidence.Type, evidence.ToNodeId, ReinforcementSignal.SuccessfulUse,
                new EdgeSource { SourceId = sourceId, RawText = answer.Question, Timestamp = _clock.UtcNow });
        }
    }

    // ======================================================================================

    private const int MaxDepth = 8;
    private const int MaxClosure = 64;
    private const int MaxSolutions = 256;

    /// <summary>What wh-words and indefinites compile to: stand-ins for an unknown, never an answer.</summary>
    private static readonly HashSet<string> Placeholders = new(StringComparer.Ordinal)
        { "someone", "something", "place", "time", "thing", "way", "because" };

    private static readonly HashSet<string> Hierarchy = new(StringComparer.Ordinal) { "IS", "KIND" };

    /// <summary>Relations that say where something is; BE_SOMEWHERE (where-questions) is answered by any of them.</summary>
    private static bool Spatial(string core) => FactTimeline.IsPlace(core);

    /// <summary>Attitudes are about the kind itself: liking one cat does not show liking cats.</summary>
    private static readonly HashSet<string> KindObjectCores = new(StringComparer.Ordinal)
        { "FEEL(GOOD)", "FEEL(BAD)", "FEEL", "WANT", "DONT_WANT", "KNOW", "THINK", "LIKE" };

    private static readonly HashSet<string> StoryRoles = new(StringComparer.Ordinal)
        { "ACTOR", "OBJECT", "RECIPIENT", "ATTRIBUTE", "LOCATION", "TARGET", "SOURCE", "INSTRUMENT", "TIME", "TOPIC", "BENEFICIARY" };

    /// <summary>Operators that keep the fact true: very big is big, all dogs have legs → dogs have legs.</summary>
    private static readonly HashSet<string> Neutral = new(StringComparer.Ordinal) { "VERY", "ALL" };

    /// <summary>Operators that put the fact in someone's mouth or mind, or in a hypothetical: not asserted.</summary>
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal) { "QUESTION", "IF", "THINK", "SAY", "WANT", "DONT_WANT" };

    private static readonly HashSet<string> Qualifiers = new(StringComparer.Ordinal) { "SOME", "MANY", "FEW", "MUCH", "LITTLE" };

    /// <summary>Evaluator and descriptor primes that exclude each other.</summary>
    private static readonly Dictionary<string, string> OppositePrimes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["big"] = "small", ["small"] = "big", ["good"] = "bad", ["bad"] = "good",
        ["near"] = "far", ["far"] = "near", ["live"] = "die", ["die"] = "live"
    };

    /// <summary>OtherTime: it bears on the fact, but not on the time asked about (he had it; the question is whether he has it).</summary>
    private enum Polarity { Positive, Negative, Possible, Partial, Conflicting, Reported, OtherTime }

    private static bool IsStory(string id) => id.StartsWith("story:", StringComparison.Ordinal);

    private static bool Asserted(SemanticEdge edge) => edge.Sources.Count > 0 && edge.Confidence > 0;

    /// <summary>
    /// What an edge with these operators says about a goal with those: positive, negative, possible (MAYBE, or only
    /// able to), partial (SOME / MANY / FEW), reported (THINK / SAY / IF / WANT / QUESTION), or null when it does not
    /// bear on the goal at all.
    /// </summary>
    private static Polarity? Classify(IEnumerable<string> edgeOperators, IEnumerable<string> goalOperators)
    {
        var edge = edgeOperators.Where(w => !Neutral.Contains(w)).ToList();
        var goal = goalOperators.Where(w => !Neutral.Contains(w)).ToList();

        var edgeReported = edge.Where(Reported.Contains).ToList();
        var goalReported = goal.Where(Reported.Contains).ToList();
        if (goalReported.Any(w => !edgeReported.Contains(w))) return null;
        if (edgeReported.Any(w => !goalReported.Contains(w))) return Polarity.Reported;
        edge.RemoveAll(Reported.Contains);
        goal.RemoveAll(Reported.Contains);

        var edgeCan = edge.Remove("CAN");
        var goalCan = goal.Remove("CAN");
        var edgeNot = edge.Remove("NOT");
        var goalNot = goal.Remove("NOT");
        var edgeMaybe = edge.Remove("MAYBE");
        goal.Remove("MAYBE");
        var edgeQualified = edge.RemoveAll(Qualifiers.Contains) > 0;
        goal.RemoveAll(Qualifiers.Contains);
        if (edge.Count > 0 || goal.Count > 0) return null;

        var polarity = edgeNot == goalNot ? Polarity.Positive : Polarity.Negative;
        // Being able to is not doing ("Rex can swim" only suggests he swims); not being able to rules it out
        if (edgeCan && !goalCan) return polarity == Polarity.Negative ? Polarity.Negative : Polarity.Possible;
        // Doing shows being able to; not doing shows nothing about ability
        if (goalCan && !edgeCan) return polarity == Polarity.Positive ? Polarity.Positive : null;
        if (edgeMaybe) return Polarity.Possible;
        if (edgeQualified) return Polarity.Partial;
        return polarity;
    }

    private static Polarity Flip(Polarity p) => p switch
    {
        Polarity.Positive => Polarity.Negative,
        Polarity.Negative => Polarity.Positive,
        _ => p
    };

    private static string Lower(Polarity p) => p == Polarity.OtherTime ? "other-time" : p.ToString().ToLowerInvariant();

    // ------------------------------------------------------------------ goals

    /// <summary>A known node, or an unknown (optionally of a kind: the question's "a dog").</summary>
    private sealed class Term
    {
        public Term(string id, bool isVar, string? type, string label, string? wh = null)
        {
            Id = id;
            IsVar = isVar;
            Type = type;
            Label = label;
            Wh = wh;
        }

        public string Id { get; }
        public bool IsVar { get; }
        public string? Type { get; }
        public string Label { get; }

        /// <summary>The wh-phrase that asks for this unknown: which, what, how many, how much, what kind, or how (a degree).</summary>
        public string? Wh { get; }

        /// <summary>What the question asks for: a wh-word's stand-in (who, what, where) or a wh-phrase's noun (which dog).</summary>
        public bool Asked => IsVar && (Wh != null || Placeholders.Contains(Id));

        /// <summary>The unknown is a dimension's value (what color, how big) rather than a thing.</summary>
        public bool IsDimension => Type != null && Lexicon.AdjectiveClasses.ContainsKey(Type);

        /// <summary>"What kind of dog": a kind below the named one, not an individual.</summary>
        public bool KindOf => Wh?.EndsWith(" kind", StringComparison.Ordinal) == true;

        /// <summary>"How many cats": the answer is a number.</summary>
        public bool Counted => Wh is "how many" or "how much";

        public override string ToString() => IsVar ? $"?{Label}" : Label;
    }

    private abstract class Goal
    {
        public List<string> Operators { get; init; } = new();

        /// <summary>The time asked about: the question's tense, or any time for a phrase that only identifies ("Dustin's car").</summary>
        public TimeLens Lens { get; set; } = TimeLens.Present;
        public abstract IEnumerable<Term> Terms { get; }
        public abstract override string ToString();
    }

    private sealed class RelationGoal : Goal
    {
        public string Core { get; init; } = string.Empty;
        public Term From { get; init; } = null!;
        public Term To { get; init; } = null!;

        public override IEnumerable<Term> Terms => new[] { From, To };
        public bool IsHierarchy => Hierarchy.Contains(Core);
        public bool IsPlace => Core is "BE_SOMEWHERE" or "INSIDE";

        /// <summary>Asked about a kind as object, members of the kind count ("Does Dustin have a dog?" ← has Rex, a dog).</summary>
        public bool Downward => !IsHierarchy && !KindObjectCores.Contains(Core);

        public bool Matches(string edgeCore) =>
            Core == "BE_SOMEWHERE" ? Spatial(edgeCore) : IsHierarchy ? Hierarchy.Contains(edgeCore) : edgeCore == Core;

        public override string ToString() => $"{RelationType.Compose(Operators, Core)}: {{{From}, {To}}}";
    }

    private sealed class StoryGoal : Goal
    {
        public string Event { get; init; } = string.Empty;
        public List<(string Role, Term Term)> Roles { get; init; } = new();

        public override IEnumerable<Term> Terms => Roles.Select(r => r.Term);

        public override string ToString() =>
            $"{RelationType.Compose(Operators, "EVENT")}: {{{Event}, {string.Join(", ", Roles.Select(r => $"{r.Role} {r.Term}"))}}}";
    }

    /// <summary>What an attitude is about: a stored story to be found, down through any attitude inside it.</summary>
    private sealed class ContentPattern
    {
        public string Event { get; init; } = string.Empty;
        public string Prime { get; init; } = string.Empty;
        public bool Negative { get; init; }

        /// <summary>CAN / MAYBE inside the content: "believes that Rex can swim".</summary>
        public HashSet<string> Modality { get; init; } = new(StringComparer.Ordinal);

        /// <summary>Told as earlier than the attitude itself ("believes that John was rich").</summary>
        public bool Earlier { get; init; }
        public List<(string Role, Term Term)> Roles { get; init; } = new();
        public ContentPattern? Inner { get; init; }

        public IEnumerable<Term> Terms => Roles.Select(r => r.Term).Concat(Inner?.Terms ?? Enumerable.Empty<Term>());

        public override string ToString() =>
            $"{(Negative ? "not " : "")}{Event}, {string.Join(", ", Roles.Select(r => $"{r.Role} {r.Term}"))}{(Inner == null ? "" : $", CONTENT [{Inner}]")}";
    }

    /// <summary>
    /// Who knows, thinks or says that P. Answered only by what was said of the holder: that P is so does not show that
    /// anyone knows it, and that someone else thinks P shows nothing about this one.
    /// </summary>
    private sealed class AttitudeGoal : Goal
    {
        public string Core { get; init; } = string.Empty;
        public Term Holder { get; init; } = null!;
        public Term? Recipient { get; init; }
        public ContentPattern Content { get; init; } = null!;

        public override IEnumerable<Term> Terms => new[] { Holder }.Concat(Recipient == null ? Array.Empty<Term>() : new[] { Recipient }).Concat(Content.Terms);

        public override string ToString() => $"{RelationType.Compose(Operators, Core)}: {{{Holder}, [{Content}]}}{(Recipient == null ? "" : $" to {Recipient}")}";
    }

    /// <summary>NOT(THINK) → [NOT] + THINK. (RelationType.Parse keeps a relation named like an operator whole.)</summary>
    private static (List<string> Operators, string Core) SplitAttitude(string type)
    {
        var parts = type.TrimEnd(')').Split('(');
        return (parts[..^1].ToList(), parts[^1]);
    }

    private static readonly HashSet<string> Attitudes = new(StringComparer.Ordinal) { "KNOW", "THINK", "SAY", "WANT", "HEAR", "SEE" };

    /// <summary>
    /// The goals a sentence sets. A question's are its QUESTION(...) facts, less the QUESTION; a statement's
    /// (<paramref name="claims"/>) are the facts it asserts, operators and all ("Pingu cannot fly" asks for NOT(CAN)).
    /// Either way, someone or something the sentence introduces ("a dog") is an unknown to be found.
    /// </summary>
    private static List<Goal> BuildGoals(SemanticResult result, bool claims = false, RgTreeDto? question = null)
    {
        var triples = result.Triples;
        var introduced = triples.Where(t => t.Provenance.ScriptId == "referent")
            .GroupBy(t => t.ResolvedSubjectId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (Kind: g.First().ResolvedObjectId, Resolution: g.First().Metadata.GetValueOrDefault("resolution") ?? string.Empty),
                StringComparer.Ordinal);

        Term TermFor(string id, string name)
        {
            if (introduced.TryGetValue(id, out var referent))
            {
                // "which dog" asks for a dog; "what colour" for a value of the color dimension
                var wh = referent.Resolution.StartsWith("wh:", StringComparison.Ordinal) ? referent.Resolution[3..] : null;
                var kind = wh != null && Lexicon.DimensionNouns.TryGetValue(referent.Kind, out var dimension) ? dimension : referent.Kind;
                return new Term(id, true, kind, kind, wh);
            }
            return Placeholders.Contains(id) ? new Term(id, true, null, id) : new Term(id, false, null, name);
        }

        var goals = new List<Goal>();
        var storyIds = new List<string>();

        // "Does Anna know that Max owns a car?": the clause inside is what is known, not what is asked
        List<(string Role, Term Term)> RolesOf(string storyId) => triples
            .Where(t => t.ResolvedSubjectId == storyId && StoryRoles.Contains(t.Type) && t.Provenance.ScriptId == "story_instance")
            .Select(t => (t.Type, TermFor(t.ResolvedObjectId, t.Object))).ToList();
        var embedded = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        ContentPattern Pattern(StoryInstance story)
        {
            embedded[story.InstanceId] = story.Roles.Where(r => StoryRoles.Contains(r.Key)).SelectMany(r => r.Value).ToHashSet(StringComparer.Ordinal);
            var inner = result.Stories.FirstOrDefault(s => s.ParentInstanceId == story.InstanceId && s.Relation == "ccomp");
            var above = result.Stories.FirstOrDefault(s => s.InstanceId == story.ParentInstanceId);
            return new ContentPattern
            {
                Event = story.Event, Prime = story.Prime,
                Negative = triples.Any(t => t.ResolvedSubjectId == story.InstanceId && t.Type == "EVENT" && t.Metadata.GetValueOrDefault("polarity") == "negative"),
                Modality = story.Operators.Where(o => o is "CAN" or "MAYBE").ToHashSet(StringComparer.Ordinal),
                Earlier = story.Tense == "past" && above?.Tense != "past",
                Roles = RolesOf(story.InstanceId),
                Inner = inner == null ? null : Pattern(inner)
            };
        }
        foreach (var t in triples)
        {
            var (operators, attitude) = SplitAttitude(t.Type);
            if (t.IsStoryEdge || !Attitudes.Contains(attitude) || !claims && !operators.Contains("QUESTION")) continue;
            var content = result.Stories.FirstOrDefault(s => s.InstanceId == t.ResolvedObjectId && s.Relation == "ccomp");
            // An attitude inside another's content is part of that content
            if (content == null || content.ParentInstanceId != result.Story?.InstanceId) continue;
            var recipient = RolesOf(t.Provenance.ParseNodeId).Where(r => r.Role == "RECIPIENT").Select(r => r.Term).FirstOrDefault();
            goals.Add(new AttitudeGoal
            {
                Core = attitude, Operators = Asked(operators), Holder = TermFor(t.ResolvedSubjectId, t.Subject), Recipient = recipient,
                Content = Pattern(content), Lens = TenseOf(t.Provenance.ParseNodeId)
            });
            // Stating that someone knows P also states P
            if (claims && attitude == "KNOW") embedded.Clear();
        }
        // The content's own claim is covered by its story; what its phrases add ("a red car") still has to fit
        bool Embedded(TripleFact t) => embedded.ContainsKey(t.ResolvedObjectId)
            || embedded.TryGetValue(t.Provenance.ParseNodeId, out var roles)
               && (roles.Contains(t.ResolvedSubjectId) && roles.Contains(t.ResolvedObjectId) || IsStory(t.ResolvedObjectId));

        foreach (var t in triples)
        {
            if (Embedded(t)) continue;
            if (t.IsStoryEdge || t.Provenance.ScriptId == "referent" || t.Metadata.GetValueOrDefault("lexical") == "true"
                || t.Provenance.ScriptId.StartsWith("molecule:", StringComparison.Ordinal))
                continue;
            var type = RelationType.Parse(t.Type);
            if (!claims && !type.Wrappers.Contains("QUESTION")) continue;
            if (IsStory(t.ResolvedObjectId))
            {
                // "Did Rex eat?" — the verb relation points at its own story: ask for the event instead
                if (!storyIds.Contains(t.ResolvedObjectId)) storyIds.Add(t.ResolvedObjectId);
                continue;
            }
            // "Where did John move?" asks where the move went, not where John is
            if (type.Core == "BE_SOMEWHERE" && t.Provenance.ScriptId == "where_question"
                && result.Stories.FirstOrDefault(s => s.InstanceId == t.Provenance.ParseNodeId)?.Prime == "MOVE")
                continue;
            var from = TermFor(t.ResolvedSubjectId, t.Subject);
            var to = TermFor(t.ResolvedObjectId, t.Object);
            var core = type.Core;
            // "What color is Rex?" is not asking what Rex is: it asks for his descriptor that is a color
            if (Hierarchy.Contains(core) && to.Asked && to.IsDimension) core = "DESCRIPTOR";
            // "How big is Rex?": big only names the dimension (size); the value is the unknown. One unknown per subject
            // and dimension, so "how huge" (huge, and VERY big) asks once.
            if (core == "DESCRIPTOR" && t.Metadata.GetValueOrDefault("wh") == "how" && Lexicon.DimensionOf(t.Object) is { } asked)
                to = new Term($"how:{from.Id}:{asked}", true, asked, asked, "how");
            goals.Add(new RelationGoal
            {
                Core = core, Operators = Asked(type.Wrappers), From = from, To = to,
                Lens = !FactTimeline.IsState(core) ? TenseOf(t.Provenance.ParseNodeId)
                    : TimeLens.Of(t.Provenance.When) with { Living = FactTimeline.IsPlace(core) && Living(t.Provenance.ParseNodeId) }
            });
        }

        bool Living(string storyId) => result.Stories.FirstOrDefault(s => s.InstanceId == storyId)?.Prime == "LIVE";

        // An event is asked about in its own tense; that decides which of its participants' states are looked at
        TimeLens TenseOf(string storyId) => result.Stories.FirstOrDefault(s => s.InstanceId == storyId)?.Tense == "past"
            ? new TimeLens(LensKind.Past) : TimeLens.Present;

        // A question asks whether its facts hold; a statement asserts them, so its operators are part of what is checked
        List<string> Asked(IEnumerable<string> operators) => claims ? operators.ToList() : operators.Where(o => o != "QUESTION").ToList();

        foreach (var storyId in storyIds)
        {
            var story = result.Stories.FirstOrDefault(s => s.InstanceId == storyId);
            if (story == null || story.Event.Length == 0) continue;
            // Living somewhere is a state that can end; that it was once told as an event would go on for ever
            if (story.Prime == "LIVE" && goals.Any(g => g.Lens.Living)) continue;
            goals.Add(new StoryGoal
            {
                Event = story.Event,
                Operators = Asked(story.Operators),
                Lens = TenseOf(storyId),
                Roles = triples
                    .Where(t => t.ResolvedSubjectId == storyId && StoryRoles.Contains(t.Type) && t.Provenance.ScriptId == "story_instance")
                    .Select(t => (t.Type, TermFor(t.ResolvedObjectId, t.Object)))
                    .ToList()
            });
        }
        foreach (var goal in goals.OfType<RelationGoal>().Where(g => FactTimeline.IsState(g.Core)))
        {
            if (question?.Earlier == true) goal.Lens = goal.Lens with { Earlier = true, Latest = question.WhWord == "where" };
            if (question?.Change != null) goal.Lens = TimeLens.Any with { Living = goal.Lens.Living };
        }
        return goals.DistinctBy(g => (g.ToString(), g.Lens)).ToList();
    }

    /// <summary>Known ends first, so every later goal starts from something bound; relation goals before story goals.</summary>
    private static List<Goal> Order(List<Goal> goals)
    {
        var ordered = new List<Goal>();
        var bound = new HashSet<string>(StringComparer.Ordinal);
        var rest = goals.ToList();
        while (rest.Count > 0)
        {
            int Openness(Goal g)
            {
                var unbound = g.Terms.Count(t => t.IsVar && !bound.Contains(t.Id));
                return unbound == 0 ? 0 : g.Terms.Count() > unbound ? 1 : 2;
            }
            var next = rest.OrderBy(Openness).ThenBy(g => g is StoryGoal ? 1 : 0).ThenBy(goals.IndexOf).First();
            ordered.Add(next);
            rest.Remove(next);
            foreach (var t in next.Terms.Where(t => t.IsVar)) bound.Add(t.Id);
        }
        return ordered;
    }

    // ------------------------------------------------------------------ evidence

    private sealed record Proof(SemanticEdge Edge, string Rule, Polarity Polarity);

    /// <summary>One piece of evidence for a goal, with the edges it leans on (type and containment chains).</summary>
    private sealed record Claim(Proof Proof, IReadOnlyList<Proof> Support, string? Relation = null)
    {
        public double Confidence => Combined(Edges);

        public IEnumerable<Proof> Proofs => Support.Append(Proof);

        public IEnumerable<SemanticEdge> Edges => Proofs.Select(p => p.Edge);
    }

    /// <summary>
    /// How far a set of edges can be trusted together. Edges asserted by the same sentence are one piece of evidence
    /// ("Rex is in the garden" writes both BE_SOMEWHERE and INSIDE), so they count once, at their best; separate
    /// sentences must all hold, so their confidences multiply.
    /// </summary>
    private static double Combined(IEnumerable<SemanticEdge> edges)
    {
        var groups = new List<(HashSet<string> Assertions, double Confidence)>();
        foreach (var edge in edges.DistinctBy(e => e.Id))
        {
            var assertions = AssertionKeys(edge).ToHashSet(StringComparer.Ordinal);
            var merged = (Assertions: assertions, edge.Confidence);
            foreach (var group in groups.Where(g => g.Assertions.Overlaps(assertions)).ToList())
            {
                merged.Assertions.UnionWith(group.Assertions);
                merged.Confidence = Math.Max(merged.Confidence, group.Confidence);
                groups.Remove(group);
            }
            groups.Add(merged);
        }
        return groups.Aggregate(1.0, (c, g) => c * g.Confidence);
    }

    /// <summary>Where an edge was asserted: one key per source and sentence.</summary>
    private static IEnumerable<string> AssertionKeys(SemanticEdge edge) =>
        edge.Sources.Select(s => $"{s.SourceId}|{s.Provenance?.SentenceId ?? s.RawText}");

    private sealed class Outcome
    {
        /// <summary>Null: nothing read so far bears on the goal.</summary>
        public Polarity? Polarity { get; init; }

        /// <summary>0 = about the thing itself; n = from a kind n steps up (or a place n containers out).</summary>
        public int Level { get; init; }

        public List<Claim> Claims { get; init; } = new();
        public List<Proof> Context { get; init; } = new();

        public double Confidence => Claims.Count == 0 ? 0 : Claims.Max(c => c.Confidence);

        /// <summary>Not read as such: inherited from a kind, concluded up a kind chain, or from a containing place.</summary>
        public bool Inferred => Level > 0 || Claims.Any(c => c.Proofs.Any(p => p.Rule is "inherited" or "subsumption" or "contained"));

        /// <summary>The strongest claim: alternatives for the same goal do not all need to hold.</summary>
        public Claim? Best => Claims.OrderByDescending(c => c.Confidence).FirstOrDefault();

        /// <summary>The relation that answered (INSIDE rather than BE_SOMEWHERE for a where-question).</summary>
        public string? Relation => Claims
            .Select(c => c.Relation ?? RelationType.Parse(c.Proof.Edge.Type).Core)
            .OrderBy(r => r == "BE_SOMEWHERE" ? 1 : 0)
            .FirstOrDefault();

        public static Outcome Unknown(List<Proof>? context = null) => new() { Context = context ?? new List<Proof>() };
    }

    private static IEnumerable<Proof> Support(IEnumerable<SemanticEdge> path, string rule) =>
        path.Select(e => new Proof(e, rule, Polarity.Positive));

    /// <summary>
    /// Evidence at one level: both ways is conflicting; otherwise the strongest kind present decides
    /// (positive / negative, then partial, then possible). Reported claims never decide.
    /// </summary>
    private static Outcome? Decide(List<Claim> claims, int level, List<Proof> context)
    {
        var decisive = claims.Where(c => c.Proof.Polarity != Polarity.Reported).ToList();
        if (decisive.Count == 0) return null;
        bool Has(Polarity p) => decisive.Any(c => c.Proof.Polarity == p);
        var polarity = Has(Polarity.Positive) && Has(Polarity.Negative) ? Polarity.Conflicting
            : Has(Polarity.Positive) ? Polarity.Positive
            : Has(Polarity.Negative) ? Polarity.Negative
            : Has(Polarity.Partial) ? Polarity.Partial
            : Polarity.Possible;
        var chosen = polarity == Polarity.Conflicting
            ? decisive.Where(c => c.Proof.Polarity is Polarity.Positive or Polarity.Negative).ToList()
            : decisive.Where(c => c.Proof.Polarity == polarity).ToList();
        return new Outcome { Polarity = polarity, Level = level, Claims = chosen, Context = context };
    }

    /// <summary>
    /// The most specific level with evidence decides, so exceptions beat defaults ("Penguins cannot fly" beats
    /// "Birds can fly" for Pingu, instance beats kind, kind beats superkind).
    /// </summary>
    private static Outcome? MostSpecific(IEnumerable<(int Level, Claim Claim)> claims, List<Proof> context)
    {
        foreach (var level in claims.GroupBy(c => c.Level).OrderBy(g => g.Key))
        {
            if (Decide(level.Select(c => c.Claim).ToList(), level.Key, context) is { } outcome) return outcome;
        }
        return null;
    }

    /// <summary>Weak claims that went the other way, kept as context so the answer still shows what was set aside.</summary>
    private static Outcome Outweigh(Outcome outcome, IEnumerable<Claim> weak)
    {
        var against = weak.Where(c => c.Proof.Polarity != outcome.Polarity).Select(c => c.Proof with { Rule = "outweighed" }).ToList();
        if (against.Count == 0) return outcome;
        return new Outcome { Polarity = outcome.Polarity, Level = outcome.Level, Claims = outcome.Claims, Context = outcome.Context.Concat(against).ToList() };
    }

    private sealed record Solution(Dictionary<string, string> Bindings, List<(Goal Goal, Outcome Outcome)> Outcomes)
    {
        public string Verdict
        {
            get
            {
                var polarities = Outcomes.Select(o => o.Outcome.Polarity).ToList();
                // The car is red, so it is not known as blue; but that is not shown to be something she does not know
                if (Outcomes.Any(o => o.Goal is AttitudeGoal) && !Outcomes.Any(o => o.Goal is AttitudeGoal && o.Outcome.Polarity == Polarity.Negative)
                    && polarities.Contains(Polarity.Negative))
                    return Verdicts.Unknown;
                if (polarities.Contains(Polarity.Negative)) return Verdicts.No;
                if (polarities.Contains(null)) return Verdicts.Unknown;
                if (polarities.Contains(Polarity.Conflicting)) return Verdicts.Conflicting;
                if (polarities.Contains(Polarity.Possible)) return Verdicts.Maybe;
                if (polarities.Contains(Polarity.Partial)) return Verdicts.Partly;
                return Verdicts.Yes;
            }
        }

        /// <summary>The outcomes the verdict rests on: the denials for a no, everything known otherwise.</summary>
        public IEnumerable<Outcome> Deciding => Verdict == Verdicts.No
            ? Outcomes.Select(o => o.Outcome).Where(o => o.Polarity == Polarity.Negative)
            : Outcomes.Select(o => o.Outcome).Where(o => o.Polarity != null);

        public double Confidence => Verdict == Verdicts.Unknown ? 0
            : Verdict == Verdicts.No ? Deciding.Max(o => o.Confidence)
            : Combined(Edges);

        /// <summary>Every goal's strongest claim, together: what the verdict needs to be true at once.</summary>
        public IEnumerable<SemanticEdge> Edges => Deciding.Select(o => o.Best).Where(c => c != null).SelectMany(c => c!.Edges);

        public bool Inferred => Deciding.Any(o => o.Inferred);
    }

    private static int Rank(string verdict) => verdict switch
    {
        Verdicts.Yes => 0,
        Verdicts.Partly => 1,
        Verdicts.Maybe => 2,
        Verdicts.Conflicting => 3,
        Verdicts.No => 4,
        _ => 5
    };

    // ======================================================================================

    /// <summary>One question against the graph, with per-question caches of edges, names and type closures.</summary>
    private sealed class Session
    {
        private sealed record Step(string Node, int Distance, List<SemanticEdge> Path);

        private sealed record RoleMatch(Dictionary<string, string> Added, List<Proof> Support, int Level);

        private readonly IFactReader _repository;
        private readonly Dictionary<string, IReadOnlyList<SemanticEdge>> _edges = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SemanticNode?> _nodes = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Node, TimeLens Lens), List<Step>> _supertypes = new();
        private readonly Dictionary<(string Node, TimeLens Lens), List<Step>> _subtypes = new();
        private readonly Dictionary<(string Node, TimeLens Lens), List<Step>> _containers = new();

        /// <summary>The story edge each when / why / where item was read from.</summary>
        private readonly Dictionary<AnswerItem, SemanticEdge> _itemEdges = new(ReferenceEqualityComparer.Instance);

        private readonly double _decidingReliability;

        public Session(IFactReader repository, double decidingReliability)
        {
            _repository = repository;
            _decidingReliability = decidingReliability;
        }

        /// <summary>Leans on an edge below the deciding reliability (an LLM restating itself, a rumor) or one a reviewer overruled.</summary>
        private bool Weak(Claim claim) => claim.Edges.Any(Weak);

        private bool Weak(SemanticEdge edge) => edge.Confidence < _decidingReliability
            || edge.Metadata.GetValueOrDefault(ReviewService.ReviewKey) == ReviewService.Overruled;

        /// <summary>The time the goal being solved asks about. Every edge the solver reads is read through it.</summary>
        private TimeLens _lens = TimeLens.Any;

        /// <summary>The question is where someone lives: a visit is not worth mentioning as the end of it.</summary>
        private bool _living;

        /// <summary>
        /// A denial about one individual, which does not deny its kind: having sold one truck is not having no truck. "Dustin
        /// does not have a car" also names an individual, but one that sentence itself introduced: it stands for any car.
        /// </summary>
        private async Task<bool> DeniesOneOnlyAsync(SemanticEdge edge, RelationType type, string individual)
        {
            if (!type.Wrappers.Contains("NOT") || !individual.Contains('#')) return false;
            var introducedBy = (await EdgesAsync(individual))
                .Where(e => e.FromNodeId == individual && e.Type == "IS").SelectMany(e => e.Sources)
                .Where(s => s.Provenance?.ScriptId == "referent").Select(s => s.Provenance!.SentenceId).ToHashSet(StringComparer.Ordinal);
            return edge.Sources.All(s => s.Provenance != null && (s.Provenance.ScriptId.StartsWith("molecule:", StringComparison.Ordinal)
                || introducedBy.Count > 0 && s.Provenance.SentenceId.Length > 0 && !introducedBy.Contains(s.Provenance.SentenceId)));
        }

        private async Task<bool> HoldsAsync(SemanticEdge edge) => FactTimeline.Bears(edge, await HistoryAsync(edge.FromNodeId), _lens, Weak);

        private readonly Dictionary<string, FactHistory> _histories = new(StringComparer.Ordinal);

        private async Task<FactHistory> HistoryAsync(string node)
        {
            if (!_histories.TryGetValue(node, out var history)) _histories[node] = history = await FactHistory.LoadAsync(node, EdgesAsync);
            return history;
        }

        /// <summary>
        /// The most specific level decides, among the stronger claims first. Weak claims decide only when no stronger
        /// claim bears on the goal at any level; when stronger evidence decides, the weak claims it went against are
        /// returned as context.
        /// </summary>
        private Outcome? DecideLevels(IEnumerable<(int Level, Claim Claim)> claims, List<Proof> context)
        {
            var all = claims.ToList();
            var weak = all.Where(c => Weak(c.Claim)).ToList();
            if (MostSpecific(all.Where(c => !Weak(c.Claim)), context) is { } outcome) return Outweigh(outcome, weak.Select(c => c.Claim));
            return MostSpecific(weak, context);
        }

        public async Task<Answer> AnswerAsync(SentenceReading sentence, SemanticResult reading)
        {
            var answer = new Answer { Question = sentence.Text, SentenceId = sentence.SentenceId, WhWord = sentence.RgTree.WhWord };
            var goals = BuildGoals(reading, question: sentence.RgTree);
            answer.Goals = goals.Select(g => g.ToString()).ToList();
            _living = goals.Any(g => g.Lens.Living);
            if (goals.Count == 0)
            {
                answer.Text = "Unknown: the question names nothing to look for.";
                return answer;
            }

            var solutions = new List<Solution>();
            await SolveAsync(Order(goals), 0, new Dictionary<string, string>(StringComparer.Ordinal), new List<(Goal, Outcome)>(), solutions);
            solutions = await ScopeQuantitiesAsync(solutions);
            answer.Context = await RenderAsync(solutions.SelectMany(s => s.Outcomes).SelectMany(o => o.Outcome.Context));

            if (sentence.RgTree.Change is { } change) await AnswerChangeAsync(answer, change, solutions);
            else if (answer.WhWord == null) await AnswerYesNoAsync(answer, goals, solutions);
            else await AnswerWhAsync(answer, goals, solutions);
            return answer;
        }

        // ------------------------------------------------------------------ answers

        private async Task AnswerYesNoAsync(Answer answer, List<Goal> goals, List<Solution> solutions)
        {
            var best = Best(goals, solutions);
            answer.Verdict = best?.Verdict ?? Verdicts.Unknown;
            answer.Confidence = best?.Confidence ?? 0;
            answer.Evidence = best == null ? new List<AnswerEvidence>() : await RenderAsync(best.Deciding.SelectMany(o => o.Claims).SelectMany(c => c.Proofs));
            answer.Text = Line(answer.Verdict, answer.Evidence, answer.Context);
        }

        /// <summary>
        /// A statement, checked: its facts are goals exactly as "is it so?" would set them, so a claim is supported or
        /// contradicted by the same evidence and inference that would answer the question.
        /// </summary>
        public async Task<SentenceCheck> CheckAsync(SentenceReading sentence, SemanticResult reading)
        {
            var check = new SentenceCheck { Sentence = sentence.Text, SentenceId = sentence.SentenceId };
            var goals = BuildGoals(reading, claims: true);
            if (goals.Count == 0)
            {
                check.Text = "Nothing to check.";
                return check;
            }

            var solutions = new List<Solution>();
            await SolveAsync(Order(goals), 0, new Dictionary<string, string>(StringComparer.Ordinal), new List<(Goal, Outcome)>(), solutions);
            solutions = await ScopeQuantitiesAsync(solutions);
            check.Context = await RenderAsync(solutions.SelectMany(s => s.Outcomes).SelectMany(o => o.Outcome.Context));

            var best = Best(goals, solutions);
            check.Verdict = ClaimVerdict(best?.Verdict ?? Verdicts.Unknown);
            check.Confidence = best?.Confidence ?? 0;
            check.Evidence = best == null ? new List<AnswerEvidence>() : await RenderAsync(best.Deciding.SelectMany(o => o.Claims).SelectMany(c => c.Proofs));
            foreach (var goal in goals)
            {
                var outcome = best?.Outcomes.FirstOrDefault(o => o.Goal == goal).Outcome;
                check.Claims.Add(new ClaimCheck
                {
                    Claim = goal.ToString(),
                    Verdict = outcome?.Polarity switch
                    {
                        Polarity.Positive => ClaimVerdicts.Supported,
                        Polarity.Negative => ClaimVerdicts.Contradicted,
                        Polarity.Possible => ClaimVerdicts.Possible,
                        Polarity.Partial => ClaimVerdicts.Partly,
                        Polarity.Conflicting => ClaimVerdicts.Disputed,
                        _ => ClaimVerdicts.New
                    },
                    Confidence = outcome?.Confidence ?? 0,
                    Evidence = outcome?.Polarity == null ? new List<AnswerEvidence>() : await RenderAsync(outcome.Claims.SelectMany(c => c.Proofs))
                });
            }
            // A new sentence is new for what it adds: name that, not the parts already known
            var added = check.Claims.Where(c => c.Verdict == ClaimVerdicts.New).Select(c => c.Claim).ToList();
            check.Text = check.Verdict == ClaimVerdicts.New ? $"New: {string.Join("; ", added)}" : Line(check.Verdict, check.Evidence, check.Context);
            return check;
        }

        private static string ClaimVerdict(string verdict) => verdict switch
        {
            Verdicts.Yes => ClaimVerdicts.Supported,
            Verdicts.No => ClaimVerdicts.Contradicted,
            Verdicts.Maybe => ClaimVerdicts.Possible,
            Verdicts.Partly => ClaimVerdicts.Partly,
            Verdicts.Conflicting => ClaimVerdicts.Disputed,
            _ => ClaimVerdicts.New
        };

        /// <summary>The solution that best answers "is it so?": best verdict, then surest, then read rather than inferred.</summary>
        private static Solution? Best(List<Goal> goals, List<Solution> solutions)
        {
            var kinds = goals.SelectMany(g => g.Terms).Where(t => t.Type != null).DistinctBy(t => t.Id)
                .ToDictionary(t => t.Id, t => t.Type!, StringComparer.Ordinal);
            // "Penguins live in some place" is not denied by "penguins cannot be in the air": one place that is not it
            // leaves the claim open. Only a denial of the stand-in itself ("not anywhere") answers no.
            var existential = goals.SelectMany(g => g.Terms).Where(t => t.IsVar && t.Wh == null && Placeholders.Contains(t.Id))
                .Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
            if (existential.Count > 0)
                solutions = solutions.Where(s => !(s.Verdict == Verdicts.No && s.Bindings.Any(b => existential.Contains(b.Key) && b.Value != b.Key))).ToList();
            return solutions
                .OrderBy(s => Rank(s.Verdict))
                .ThenByDescending(s => s.Confidence)
                .ThenBy(s => s.Inferred)
                // An individual ("Rex") explains better than the kind itself
                .ThenBy(s => s.Bindings.Count(b => kinds.GetValueOrDefault(b.Key) == b.Value))
                .ThenBy(s => string.Join("|", s.Bindings.OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => b.Value)), StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>"No: IS: {Pingu, penguin}; penguin cannot fly": the verdict and what decided it.</summary>
        private static string Line(string verdict, List<AnswerEvidence> evidence, List<AnswerEvidence> context)
        {
            var word = char.ToUpperInvariant(verdict[0]) + verdict[1..];
            // A story reads as its sentence ("penguin cannot fly"); its role edges are folded into that
            // "IS: {hair, hair}" only types a referent by its own noun: it explains nothing to a reader
            var lines = evidence
                .Where(e => !(IsStory(e.FromNodeId) && (StoryRoles.Contains(e.Type) || e.Rule == "content")))
                .Where(e => !(e.Type == "IS" && e.Line[(e.Line.IndexOf('{') + 1)..^1].Split(", ") is [var a, var b] && a == b))
                .Select(Told)
                .ToList();
            if (lines.Count > 0) return $"{word}: {string.Join("; ", lines)}";
            var reported = context.Where(e => e.Polarity != "other-time").Select(e => IsStory(e.FromNodeId) ? e.Line : e.Note ?? e.Line).ToList();
            var otherwise = context.Where(e => e.Polarity == "other-time").Select(Told).ToList();
            return word
                + (reported.Count > 0 ? $"; only reported: {string.Join("; ", reported)}" : string.Empty)
                + (otherwise.Count > 0 ? $"; at another time: {string.Join("; ", otherwise)}" : string.Empty)
                + (reported.Count + otherwise.Count > 0 ? string.Empty : ".");
        }

        private static string Told(AnswerEvidence e) => (e.Note ?? e.Line) + (e.When != null ? $" ({e.When})" : string.Empty);

        /// <summary>"When did John stop owning the truck?": the event that ended the state, or for "start" the one that began it.</summary>
        private async Task AnswerChangeAsync(Answer answer, string change, List<Solution> solutions)
        {
            foreach (var (goal, outcome) in solutions.SelectMany(s => s.Outcomes).Where(o => o.Outcome.Polarity == Polarity.Positive && o.Goal is RelationGoal g && FactTimeline.IsState(g.Core)))
            {
                foreach (var claim in outcome.Claims)
                {
                    var edge = claim.Proof.Edge;
                    var history = await HistoryAsync(edge.FromNodeId);
                    var source = change == Changes.End ? FactTimeline.Ending(edge, history, goal.Lens.Living, Weak) : FactTimeline.Beginning(edge, history, goal.Lens.Living);
                    if (source == null) continue;
                    var when = source.Provenance?.When;
                    // Told without a date, it had happened by the time it was told
                    var name = when?.Key is { } key ? when.From is { } day ? $"{key} ({day:yyyy-MM-dd})" : key : $"by {source.Timestamp:yyyy-MM-dd}";
                    if (answer.Items.Any(i => i.Name == name)) continue;
                    answer.Items.Add(new AnswerItem { NodeId = name, Name = name, Relation = "TIME", Confidence = claim.Confidence, Evidence = await RenderAsync(claim.Proofs) });
                }
            }
            answer.Evidence = answer.Items.SelectMany(i => i.Evidence).DistinctBy(e => e.EdgeId).ToList();
            answer.Verdict = answer.Items.Count > 0 ? Verdicts.Answered : Verdicts.Unknown;
            answer.Confidence = answer.Items.Count > 0 ? answer.Items.Max(i => i.Confidence) : 0;
            answer.Text = answer.Items.Count > 0 ? string.Join(", ", answer.Items.Select(i => i.Name)) : "Unknown.";
        }

        private async Task AnswerWhAsync(Answer answer, List<Goal> goals, List<Solution> solutions)
        {
            var good = solutions
                .Where(s => s.Verdict is Verdicts.Yes or Verdicts.Partly or Verdicts.Maybe or Verdicts.Conflicting)
                .OrderBy(s => Rank(s.Verdict))
                .ThenByDescending(s => s.Confidence)
                .ToList();
            var unknowns = goals.SelectMany(g => g.Terms).Where(t => t.Asked).DistinctBy(t => t.Id).ToList();
            var phrased = unknowns.Any(t => t.Wh != null);
            var items = new List<AnswerItem>();

            if (!phrased && (answer.WhWord is "when" or "why" or "how" || answer.WhWord == "where" && unknowns.Count == 0))
            {
                // The event is known; the answer hangs off the stories it was read in
                var anchor = good.FirstOrDefault();
                if (anchor != null)
                {
                    answer.Evidence = await RenderAsync(anchor.Deciding.SelectMany(o => o.Claims).SelectMany(c => c.Proofs));
                    var stories = good.SelectMany(s => s.Deciding).SelectMany(o => o.Claims).SelectMany(StoriesOf).Distinct().ToList();
                    items = answer.WhWord switch
                    {
                        "when" => await TimesAsync(stories),
                        "why" => await CausesAsync(stories),
                        "where" => await PlacesAsync(stories),
                        _ => new List<AnswerItem>()
                    };
                    // The event and the edge that places it must both hold
                    foreach (var item in items) item.Confidence = Combined(anchor.Edges.Append(_itemEdges[item]));
                }
            }
            else
            {
                foreach (var unknown in unknowns)
                {
                    var found = new List<Found>();
                    foreach (var solution in good)
                    {
                        if (!solution.Bindings.TryGetValue(unknown.Id, out var node) || found.Any(f => f.Item.NodeId == node)) continue;
                        var binding = solution.Outcomes.FirstOrDefault(o => o.Goal.Terms.Contains(unknown) && o.Outcome.Polarity != null).Outcome;
                        var name = await DescribeAsync(node);
                        // "How big is Rex?" → very big
                        if (unknown.IsDimension && binding?.Best is { } best && RelationType.Parse(best.Proof.Edge.Type).Wrappers.Contains("VERY")) name = $"very {name}";
                        var item = new AnswerItem
                        {
                            NodeId = node,
                            Name = name,
                            Relation = binding?.Relation,
                            Polarity = solution.Verdict switch
                            {
                                Verdicts.Partly => "partial",
                                Verdicts.Maybe => "possible",
                                Verdicts.Conflicting => "conflicting",
                                _ => "positive"
                            },
                            Confidence = solution.Confidence,
                            Inferred = solution.Inferred,
                            Evidence = await RenderAsync(solution.Deciding.SelectMany(o => o.Claims).SelectMany(c => c.Proofs))
                        };
                        found.Add(new Found(item, solution.Edges.ToList()));
                    }
                    if (unknown.Type != null) found = await RefineAsync(unknown, found);
                    if (unknown.Counted)
                    {
                        await CountAsync(answer, unknown, found, solutions);
                        return;
                    }
                    items.AddRange(found.Select(f => f.Item).Where(i => items.All(x => x.NodeId != i.NodeId)));
                }
                answer.Evidence = items.SelectMany(i => i.Evidence).DistinctBy(e => e.EdgeId).ToList();
            }

            answer.Items = Sorted(items);
            answer.Verdict = answer.Items.Count > 0 ? Verdicts.Answered : Verdicts.Unknown;
            answer.Confidence = answer.Items.Count > 0 ? answer.Items.Max(i => i.Confidence) : 0;
            answer.Text = answer.Items.Count > 0 ? string.Join(", ", answer.Items.Select(i => i.Name)) : "Unknown.";
        }

        private static List<AnswerItem> Sorted(IEnumerable<AnswerItem> items) => items
            .OrderBy(i => i.Polarity == "positive" ? 0 : 1)
            .ThenBy(i => i.Inferred)
            .ThenByDescending(i => i.Confidence)
            .ThenBy(i => i.Name, StringComparer.Ordinal)
            .ToList();

        /// <summary>An answer to one unknown, with the solution it came from and the edges that must hold for it.</summary>
        private sealed record Found(AnswerItem Item, List<SemanticEdge> Edges);

        /// <summary>
        /// Answers to a typed unknown ("which dog", "what animal", "what color"), cleaned up:
        ///   - the asked kind itself is no answer when something more specific was found ("which dog" → Rex, not dog);
        ///   - of two kinds one above the other, only the lower (what animal is Rex → dog, not mammal);
        ///   - "what kind of": an individual answers with its nearest kind below the asked one (Rex → poodle);
        ///   - a value read from a word's prime gives way to the word ("huge" rather than "very big" from the same sentence).
        /// </summary>
        private async Task<List<Found>> RefineAsync(Term unknown, List<Found> found)
        {
            var kind = unknown.Type!;
            if (found.Any(f => f.Item.NodeId != kind)) found = found.Where(f => f.Item.NodeId != kind).ToList();

            if (unknown.KindOf)
            {
                var kinds = new List<Found>();
                foreach (var f in found)
                {
                    if (await IsKindAsync(f.Item.NodeId))
                    {
                        kinds.Add(f);
                        continue;
                    }
                    Step? nearest = null;
                    foreach (var step in await SupertypesAsync(f.Item.NodeId))
                    {
                        if (step.Node == kind || Placeholders.Contains(step.Node) || await IsAAsync(step.Node, kind) == null) continue;
                        nearest = step;
                        break;
                    }
                    if (nearest == null || kinds.Any(k => k.Item.NodeId == nearest.Node)) continue;
                    var evidence = await RenderAsync(Support(nearest.Path, "type"));
                    f.Item.NodeId = nearest.Node;
                    f.Item.Name = await NameAsync(nearest.Node);
                    f.Item.Evidence = f.Item.Evidence.Concat(evidence).DistinctBy(e => e.EdgeId).ToList();
                    var edges = f.Edges.Concat(nearest.Path).ToList();
                    f.Item.Confidence = Combined(edges);
                    kinds.Add(f with { Edges = edges });
                }
                found = kinds;
            }

            var keep = new List<Found>();
            foreach (var f in found)
            {
                var node = f.Item.NodeId;
                var shadowed = false;
                foreach (var other in found.Where(o => o.Item.NodeId != node))
                {
                    // A kind above another answer is less specific
                    if (await IsKindAsync(node) && await IsKindAsync(other.Item.NodeId) && await IsAAsync(other.Item.NodeId, node) != null) shadowed = true;
                    // big, read from huge
                    if (Lexicon.AdjectivePrimes.TryGetValue(other.Item.NodeId, out var prime) && prime.Prime == node) shadowed = true;
                }
                if (!shadowed) keep.Add(f);
            }
            return keep;
        }

        /// <summary>
        /// "How many": each answer counts as its QUANTITY (two cats, four legs), else one for an individual. The QUANTITY
        /// of a kind must come from the sentence that matched ("Dogs have four legs"), since a kind's number belongs to
        /// what it was counted with. Several answers add up; any without a known number make the total "at least".
        /// A denial with nothing found ("Dustin does not have a car") answers none.
        /// </summary>
        private async Task CountAsync(Answer answer, Term unknown, List<Found> found, List<Solution> solutions)
        {
            var total = 0;
            var exact = true;
            var edges = new List<SemanticEdge>();
            foreach (var f in found)
            {
                edges.AddRange(f.Edges);
                var assertions = f.Edges.SelectMany(AssertionKeys).ToHashSet(StringComparer.Ordinal);
                var generic = await IsKindAsync(f.Item.NodeId);
                var quantity = (await OutAsync(f.Item.NodeId))
                    .Where(e => RelationType.Parse(e.Type) is { Core: "QUANTITY" } t && Classify(t.Wrappers, Array.Empty<string>()) == Polarity.Positive)
                    .Select(e => (Edge: e, Same: AssertionKeys(e).Any(assertions.Contains)))
                    .Where(q => q.Same || !generic)
                    .OrderByDescending(q => q.Same)
                    .ThenBy(q => q.Edge.Id, StringComparer.Ordinal)
                    .Select(q => q.Edge)
                    .FirstOrDefault();

                if (quantity != null)
                {
                    f.Item.Quantity = await NameAsync(quantity.ToNodeId);
                    f.Item.Evidence = f.Item.Evidence.Concat(await RenderAsync(new[] { new Proof(quantity, "quantity", Polarity.Positive) })).ToList();
                    f.Item.Confidence = Combined(f.Edges.Append(quantity));
                    edges.Add(quantity);
                }
                else if (!generic) f.Item.Quantity = "one";

                if (f.Item.Quantity != null && NumberValue(f.Item.Quantity) is { } n) total += n;
                else
                {
                    exact = false;
                    total += 1;
                }
            }

            answer.Items = Sorted(found.Select(f => f.Item));
            answer.Evidence = answer.Items.SelectMany(i => i.Evidence).DistinctBy(e => e.EdgeId).ToList();
            if (found.Count == 0)
            {
                var denial = solutions.Where(s => s.Verdict == Verdicts.No && s.Bindings.ContainsKey(unknown.Id)).OrderByDescending(s => s.Confidence).FirstOrDefault();
                if (denial == null)
                {
                    answer.Text = "Unknown.";
                    return;
                }
                answer.Verdict = Verdicts.Answered;
                answer.Count = 0;
                answer.Confidence = denial.Confidence;
                answer.Evidence = await RenderAsync(denial.Deciding.SelectMany(o => o.Claims).SelectMany(c => c.Proofs));
                answer.Text = "none";
                return;
            }

            answer.Verdict = Verdicts.Answered;
            answer.Confidence = Combined(edges);
            var names = found.Count > 1 ? $" ({string.Join(", ", answer.Items.Select(i => i.Name))})" : string.Empty;
            if (exact)
            {
                answer.Count = total;
                answer.Text = NumberWord(total) + names;
            }
            else answer.Text = found.Count == 1 ? answer.Items[0].Quantity ?? "some" : $"at least {NumberWord(total)}{names}";
        }

        private static int? NumberValue(string word) =>
            Lexicon.Numbers.TryGetValue(word, out var n) ? n : int.TryParse(word, out var digits) ? digits : null;

        private static string NumberWord(int n) =>
            Lexicon.Numbers.FirstOrDefault(p => p.Value == n).Key ?? n.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Stories a claim was read in: the story itself for an event, the asserting clause for a relation.</summary>
        private static IEnumerable<string> StoriesOf(Claim claim)
        {
            if (claim.Proof.Edge.Type == "EVENT" && IsStory(claim.Proof.Edge.FromNodeId)) yield return claim.Proof.Edge.FromNodeId;
            foreach (var source in claim.Proof.Edge.Sources)
            {
                if (source.Provenance?.ParseNodeId is { } story && IsStory(story)) yield return story;
            }
        }

        private async Task<List<AnswerItem>> TimesAsync(List<string> stories)
        {
            var items = new List<AnswerItem>();
            var relative = new List<AnswerItem>();
            foreach (var story in stories)
            {
                foreach (var edge in await OutAsync(story))
                {
                    if (edge.Type is "TIME" or "WHEN" or "DURATION" && edge.ToNodeId != "now")
                        items.Add(await ItemAsync(edge, edge.ToNodeId, await NameAsync(edge.ToNodeId)));
                    else if (edge.Type is "BEFORE" or "AFTER" && edge.ToNodeId == "now")
                        relative.Add(await ItemAsync(edge, edge.ToNodeId, edge.Type == "BEFORE" ? "before now" : "after now"));
                }
            }
            return (items.Count > 0 ? items : relative).DistinctBy(i => i.Name).ToList();
        }

        private async Task<List<AnswerItem>> CausesAsync(List<string> stories)
        {
            var items = new List<AnswerItem>();
            foreach (var story in stories)
            {
                foreach (var edge in (await OutAsync(story)).Where(e => e.Type == "BECAUSE"))
                    items.Add(await ItemAsync(edge, edge.ToNodeId, IsStory(edge.ToNodeId) ? await DescribeStoryAsync(edge.ToNodeId) : await DescribeAsync(edge.ToNodeId)));
            }
            return items.DistinctBy(i => i.Name).ToList();
        }

        private async Task<List<AnswerItem>> PlacesAsync(List<string> stories)
        {
            var items = new List<AnswerItem>();
            foreach (var story in stories)
            {
                foreach (var edge in (await OutAsync(story)).Where(e => e.Type is "LOCATION" or "WHERE" or "TARGET"))
                    items.Add(await ItemAsync(edge, edge.ToNodeId, await DescribeAsync(edge.ToNodeId)));
            }
            return items.DistinctBy(i => i.NodeId).ToList();
        }

        private async Task<AnswerItem> ItemAsync(SemanticEdge edge, string node, string name)
        {
            var item = new AnswerItem
            {
                NodeId = node,
                Name = name,
                Relation = edge.Type,
                Confidence = edge.Confidence,
                Evidence = await RenderAsync(new[] { new Proof(edge, "story", Polarity.Positive) })
            };
            _itemEdges[item] = edge;
            return item;
        }

        // ------------------------------------------------------------------ solving

        private async Task SolveAsync(List<Goal> goals, int index, Dictionary<string, string> bindings, List<(Goal, Outcome)> outcomes,
            List<Solution> solutions)
        {
            if (solutions.Count >= MaxSolutions) return;
            if (index == goals.Count)
            {
                solutions.Add(new Solution(new Dictionary<string, string>(bindings, StringComparer.Ordinal), outcomes.ToList()));
                return;
            }

            var goal = goals[index];
            _lens = goal.Lens;
            var matches = goal switch
            {
                RelationGoal relation => await MatchRelationAsync(relation, bindings),
                StoryGoal story => await MatchStoryAsync(story, bindings),
                AttitudeGoal attitude => await MatchAttitudeAsync(attitude, bindings),
                _ => new List<(Dictionary<string, string>, Outcome)>()
            };
            _lens = TimeLens.Any;
            if (matches.Count == 0) matches.Add((new Dictionary<string, string>(), Outcome.Unknown()));

            foreach (var (added, outcome) in matches)
            {
                foreach (var (key, value) in added) bindings[key] = value;
                outcomes.Add((goal, outcome));
                await SolveAsync(goals, index + 1, bindings, outcomes, solutions);
                outcomes.RemoveAt(outcomes.Count - 1);
                foreach (var key in added.Keys) bindings.Remove(key);
            }
        }

        private static string? Bound(Term term, Dictionary<string, string> bindings) =>
            term.IsVar ? bindings.GetValueOrDefault(term.Id) : term.Id;

        private async Task<List<(Dictionary<string, string>, Outcome)>> MatchRelationAsync(RelationGoal goal, Dictionary<string, string> bindings)
        {
            var from = Bound(goal.From, bindings);
            var to = Bound(goal.To, bindings);
            if (from != null && to != null) return new() { (new Dictionary<string, string>(), await GroundAsync(goal, from, to)) };
            if (from != null) return await ForwardAsync(goal, from);
            if (to != null) return await BackwardAsync(goal, to);

            // Neither end known: start from the members of a kind-typed unknown ("Is a dog brown?")
            var anchor = goal.From.Type != null ? goal.From : goal.To.Type != null ? goal.To : null;
            if (anchor == null) return new();
            var results = new List<(Dictionary<string, string>, Outcome)>();
            foreach (var member in await MembersAsync(anchor.Type!))
            {
                var extended = new Dictionary<string, string>(bindings, StringComparer.Ordinal) { [anchor.Id] = member.Node };
                foreach (var (added, outcome) in await MatchRelationAsync(goal, extended))
                {
                    added[anchor.Id] = member.Node;
                    results.Add((added, WithSupport(outcome, member.Path, "type")));
                }
            }
            return results;
        }

        private static Outcome WithSupport(Outcome outcome, IReadOnlyList<SemanticEdge> path, string rule) =>
            path.Count == 0 || outcome.Polarity == null ? outcome
            : new Outcome
            {
                Polarity = outcome.Polarity,
                Level = outcome.Level,
                Context = outcome.Context,
                Claims = outcome.Claims.Select(c => c with { Support = c.Support.Concat(Support(path, rule)).ToList() }).ToList()
            };

        /// <summary>Both ends known: the most specific level of the subject (itself, then its kinds) with evidence decides.</summary>
        /// <param name="inScope">When set, only these edges count (a kind's numbers, scoped to the sentence they came from).</param>
        private async Task<Outcome> GroundAsync(RelationGoal goal, string from, string to, Func<SemanticEdge, bool>? inScope = null)
        {
            if (goal.IsHierarchy) return await HierarchyAsync(goal, from, to);

            var context = new List<Proof>();
            var claims = new List<(int Level, Claim Claim)>();
            var levels = goal.IsPlace ? new List<Step> { new(from, 0, new List<SemanticEdge>()) } : await LevelsAsync(from);
            foreach (var step in levels)
            {
                var generic = await IsKindAsync(step.Node);
                foreach (var edge in await OutAsync(step.Node, anyTime: true))
                {
                    var type = RelationType.Parse(edge.Type);
                    if (!goal.Matches(type.Core) || inScope != null && !inScope(edge)) continue;
                    var target = await TargetAsync(goal, type.Core, edge.ToNodeId, to, generic);
                    if (target == null) continue;
                    // Not owning one truck is not owning no truck
                    if (target.Value.Rule == "instance-of" && await DeniesOneOnlyAsync(edge, type, edge.ToNodeId)) continue;
                    var polarity = Classify(type.Wrappers, goal.Operators);
                    if (polarity == null) continue;
                    if (target.Value.Flip) polarity = Flip(polarity.Value);
                    // Not in the garden may still be in the city
                    if (target.Value.Rule == "contained" && polarity == Polarity.Negative) continue;
                    var level = step.Distance + target.Value.Level;
                    var proof = new Proof(edge, level > 0 ? "inherited" : target.Value.Rule, polarity.Value);
                    if (polarity == Polarity.Reported)
                    {
                        context.Add(proof);
                        continue;
                    }
                    if (!await HoldsAsync(edge))
                    {
                        if (step.Distance == 0) context.Add(proof with { Polarity = Polarity.OtherTime });
                        continue;
                    }
                    claims.Add((level, new Claim(proof, Support(step.Path, "type").Concat(Support(target.Value.Path, target.Value.Rule)).ToList(), type.Core)));
                }
            }
            // Stronger evidence first, about the asked value or another on its scale; weak evidence only when there is none
            var weak = claims.Where(c => Weak(c.Claim)).ToList();
            if ((MostSpecific(claims.Where(c => !Weak(c.Claim)), context)
                 ?? await OtherValueAsync(goal, levels, to, context, inScope, c => !Weak(c))) is { } outcome)
                return Outweigh(outcome, weak.Select(c => c.Claim));
            return MostSpecific(weak, context)
                ?? await OtherValueAsync(goal, levels, to, context, inScope, Weak)
                ?? Outcome.Unknown(context);
        }

        /// <summary>
        /// Values on one scale exclude each other: hair that is brown is not black, legs that number four do not number
        /// three. Only read when nothing bears on the asked value itself, from the most specific level that states
        /// another value outright, and only for a plain or negated goal (brown hair says nothing about what it can be).
        /// </summary>
        /// <param name="accept">Which claims may count: the stronger ones, or (when there are none) the weak ones.</param>
        private async Task<Outcome?> OtherValueAsync(RelationGoal goal, List<Step> levels, string asked, List<Proof> context,
            Func<SemanticEdge, bool>? inScope, Func<Claim, bool> accept)
        {
            if (goal.Core is not ("DESCRIPTOR" or "QUANTITY")) return null;
            var operators = goal.Operators.Where(o => !Neutral.Contains(o)).ToList();
            if (operators.Any(o => o != "NOT")) return null;
            // The other value holds, so the asked one does not (and "not black" does)
            var polarity = operators.Contains("NOT") ? Polarity.Positive : Polarity.Negative;
            var askedName = await NameAsync(asked);
            foreach (var step in levels)
            {
                var claims = new List<Claim>();
                foreach (var edge in await OutAsync(step.Node))
                {
                    var type = RelationType.Parse(edge.Type);
                    if (type.Core != goal.Core || edge.ToNodeId == asked || !Asserted(edge) || inScope != null && !inScope(edge)) continue;
                    if (type.Wrappers.Any(w => !Neutral.Contains(w))) continue;
                    if (!Excludes(goal.Core, askedName, await NameAsync(edge.ToNodeId))) continue;
                    var claim = new Claim(new Proof(edge, "other-value", polarity), Support(step.Path, "type").ToList(), goal.Core);
                    if (accept(claim)) claims.Add(claim);
                }
                if (claims.Count > 0) return new Outcome { Polarity = polarity, Level = step.Distance, Claims = claims, Context = context };
            }
            return null;
        }

        /// <summary>Two values that cannot both hold of one thing: different numbers, or different words on a shared scale.</summary>
        private static bool Excludes(string core, string asked, string other)
        {
            if (core == "QUANTITY") return NumberValue(asked) is { } a && NumberValue(other) is { } b && a != b;
            if (AdjectiveMeaning(asked) == AdjectiveMeaning(other)) return false;
            return Lexicon.AdjectiveDimensions(asked).Intersect(Lexicon.AdjectiveDimensions(other)).Any();
        }

        /// <summary>
        /// A kind's number belongs to the sentence that gave it: "Dogs have four legs" and "Spiders have eight legs" both
        /// number the kind leg. So a QUANTITY on a kind that the solution's other goals also mention only counts when it
        /// was asserted together with what matched them ("Do dogs have eight legs?" is no, not yes).
        /// </summary>
        private async Task<List<Solution>> ScopeQuantitiesAsync(List<Solution> solutions)
        {
            var scoped = new List<Solution>();
            foreach (var solution in solutions)
            {
                var outcomes = solution.Outcomes.ToList();
                for (var i = 0; i < outcomes.Count; i++)
                {
                    if (outcomes[i].Goal is not RelationGoal { Core: "QUANTITY" } goal) continue;
                    var from = Bound(goal.From, solution.Bindings);
                    var to = Bound(goal.To, solution.Bindings);
                    if (from == null || to == null || !await IsKindAsync(from)) continue;
                    var others = outcomes.Where((_, j) => j != i).ToList();
                    if (!others.Any(o => o.Goal.Terms.Any(t => Bound(t, solution.Bindings) == from))) continue;
                    var anchors = others
                        .SelectMany(o => o.Outcome.Claims).SelectMany(c => c.Edges)
                        .Where(e => e.FromNodeId == from || e.ToNodeId == from)
                        .SelectMany(AssertionKeys)
                        .ToHashSet(StringComparer.Ordinal);
                    _lens = goal.Lens;
                    outcomes[i] = (goal, await GroundAsync(goal, from, to, e => AssertionKeys(e).Any(anchors.Contains)));
                    _lens = TimeLens.Any;
                }
                scoped.Add(new Solution(solution.Bindings, outcomes));
            }
            return scoped;
        }

        /// <summary>
        /// Does the edge's target answer for the asked node: itself, the same meaning, a member of the asked kind, a place
        /// inside it — or, for a statement about kinds ("legs are part of dogs"), a kind the asked node belongs to.
        /// Level counts the kind steps taken on the object side.
        /// </summary>
        private async Task<(string Rule, bool Flip, List<SemanticEdge> Path, int Level)?> TargetAsync(RelationGoal goal, string edgeCore, string target,
            string asked, bool genericSubject)
        {
            if (target == asked) return ("direct", false, new List<SemanticEdge>(), 0);
            if (goal.Core == "DESCRIPTOR" && edgeCore == "DESCRIPTOR")
            {
                var (a, aNot) = AdjectiveMeaning(target);
                var (b, bNot) = AdjectiveMeaning(asked);
                if (a == b && aNot == bNot) return ("same-meaning", false, new List<SemanticEdge>(), 0);
                if (a == b || OppositePrimes.GetValueOrDefault(a) == b && aNot == bNot) return ("opposite", true, new List<SemanticEdge>(), 0);
            }
            if (goal.IsPlace && (await ContainersAsync(target)).FirstOrDefault(c => c.Node == asked) is { } container)
                return ("contained", false, container.Path, 0);
            if (goal.Downward && await IsKindAsync(asked) && await IsAAsync(target, asked) is { Count: > 0 } down)
                return ("instance-of", false, down, 0);
            if (genericSubject && !goal.IsPlace && await IsKindAsync(target) && await IsAAsync(asked, target) is { Count: > 0 } up)
                return ("type", false, up, up.Count);
            return null;
        }

        private static (string Prime, bool Negated) AdjectiveMeaning(string adjective) =>
            Lexicon.AdjectivePrimes.TryGetValue(adjective, out var p) ? (p.Prime, p.Intensity == "NOT") : (adjective, false);

        /// <summary>IS / KIND questions: a positive chain up the hierarchy, or a denial of the asked kind (or a kind above it).</summary>
        private async Task<Outcome> HierarchyAsync(RelationGoal goal, string from, string to)
        {
            var negated = goal.Operators.Contains("NOT");
            var asked = goal.Operators.Where(o => o != "NOT").ToList();
            var context = new List<Proof>();
            var claims = new List<(int Level, Claim Claim)>();

            var path = await IsAAsync(from, to);
            if (path is { Count: > 0 } && Classify(Array.Empty<string>(), asked) == Polarity.Positive)
            {
                claims.Add((0, new Claim(new Proof(path[^1], path.Count > 1 ? "subsumption" : "direct", negated ? Polarity.Negative : Polarity.Positive),
                    Support(path.Take(path.Count - 1), "subsumption").ToList())));
            }

            // "Dogs are not cats" denies cat for every dog; denying animal denies every kind of animal
            var covering = new HashSet<string>((await SupertypesAsync(to)).Select(s => s.Node).Append(to), StringComparer.Ordinal);
            foreach (var step in await LevelsAsync(from))
            {
                foreach (var edge in await OutAsync(step.Node, anyTime: true))
                {
                    var type = RelationType.Parse(edge.Type);
                    if (!Hierarchy.Contains(type.Core)) continue;
                    var polarity = Classify(type.Wrappers, asked);
                    if (polarity is not (null or Polarity.Reported) && !await HoldsAsync(edge))
                    {
                        if (step.Distance == 0 && edge.ToNodeId == to) context.Add(new Proof(edge, "direct", Polarity.OtherTime));
                        continue;
                    }
                    if (polarity is null or Polarity.Positive) continue;
                    if (!(edge.ToNodeId == to || polarity == Polarity.Negative && covering.Contains(edge.ToNodeId))) continue;
                    if (negated) polarity = Flip(polarity.Value);
                    var proof = new Proof(edge, step.Distance > 0 ? "inherited" : "direct", polarity.Value);
                    if (polarity == Polarity.Reported)
                    {
                        context.Add(proof);
                        continue;
                    }
                    claims.Add((step.Distance, new Claim(proof, Support(step.Path, "type").ToList())));
                }
            }

            return DecideLevels(claims, context) ?? Outcome.Unknown(context);
        }

        /// <summary>Subject known, object unknown: what does Dustin have, what is Sundance, where is Rex.</summary>
        private async Task<List<(Dictionary<string, string>, Outcome)>> ForwardAsync(RelationGoal goal, string from)
        {
            var unknown = goal.To;
            var otherTimes = new List<Proof>();
            // Every level is kept: a weak claim at the most specific level must not hide stronger evidence further up
            var found = new SortedDictionary<string, List<(int Level, Claim Claim)>>(StringComparer.Ordinal);
            void Add(string candidate, int level, Claim claim)
            {
                if (!found.TryGetValue(candidate, out var claims)) found[candidate] = claims = new List<(int Level, Claim Claim)>();
                claims.Add((level, claim));
            }

            if (goal.IsHierarchy)
            {
                if (goal.Operators.Count > 0) return new();
                foreach (var step in await SupertypesAsync(from))
                {
                    if (Placeholders.Contains(step.Node) || unknown.Type != null && await IsAAsync(step.Node, unknown.Type) == null) continue;
                    Add(step.Node, step.Path.Count - 1, new Claim(new Proof(step.Path[^1], step.Path.Count > 1 ? "subsumption" : "direct", Polarity.Positive),
                        Support(step.Path.Take(step.Path.Count - 1), "subsumption").ToList()));
                }
            }
            else
            {
                var levels = goal.IsPlace ? new List<Step> { new(from, 0, new List<SemanticEdge>()) } : await LevelsAsync(from);
                foreach (var step in levels)
                {
                    foreach (var edge in await OutAsync(step.Node, anyTime: true))
                    {
                        var type = RelationType.Parse(edge.Type);
                        if (!goal.Matches(type.Core)) continue;
                        var candidate = edge.ToNodeId;
                        if (IsStory(candidate) || Placeholders.Contains(candidate)) continue;
                        var typePath = unknown.Type == null ? new List<SemanticEdge>() : await IsAAsync(candidate, unknown.Type);
                        if (typePath == null) continue;
                        var polarity = Classify(type.Wrappers, goal.Operators);
                        if (polarity is null or Polarity.Reported) continue;
                        if (unknown.Type != null && !unknown.Asked && await DeniesOneOnlyAsync(edge, type, candidate)) continue;
                        if (!await HoldsAsync(edge))
                        {
                            if (step.Distance == 0) otherTimes.Add(new Proof(edge, "direct", Polarity.OtherTime));
                            continue;
                        }
                        Add(candidate, step.Distance, new Claim(new Proof(edge, step.Distance > 0 ? "inherited" : "direct", polarity.Value),
                            Support(step.Path, "type").Concat(Support(typePath, "type")).ToList(), type.Core));
                    }
                }

                // In the garden, and the garden is in the city: also in the city
                if (goal.IsPlace)
                {
                    foreach (var (place, claims) in found.ToList())
                    {
                        var claim = DecideLevels(claims, new List<Proof>())?.Claims.Where(c => c.Proof.Polarity == Polarity.Positive)
                            .OrderBy(c => c.Relation == "BE_SOMEWHERE" ? 1 : 0).FirstOrDefault();
                        if (claim == null) continue;
                        foreach (var container in await ContainersAsync(place))
                        {
                            if (found.ContainsKey(container.Node)) continue;
                            Add(container.Node, container.Distance, claim with { Support = claim.Support.Concat(Support(container.Path, "contained")).ToList() });
                        }
                    }
                }
            }

            var results = new List<(Dictionary<string, string>, Outcome)>();
            var decided = found.Select(f => (Candidate: f.Key, Outcome: DecideLevels(f.Value, new List<Proof>())))
                .Where(d => d.Outcome != null)
                .OrderBy(d => d.Outcome!.Level);
            foreach (var (candidate, outcome) in decided)
                results.Add((new Dictionary<string, string> { [unknown.Id] = candidate }, outcome!));
            // The kind itself: "Does Dustin have a car?" ← "Dustin does not have a car."
            if (unknown.Type != null && !found.ContainsKey(unknown.Type) && await GroundAsync(goal, from, unknown.Type) is { Polarity: not null } kindOutcome)
                results.Add((new Dictionary<string, string> { [unknown.Id] = unknown.Type }, kindOutcome));
            return WithOtherTimes(results, otherTimes);
        }

        /// <summary>Nothing found that is so at the time asked about: what was so at another time is shown, and decides nothing.</summary>
        private static List<(Dictionary<string, string>, Outcome)> WithOtherTimes(List<(Dictionary<string, string>, Outcome Outcome)> results, List<Proof> otherTimes)
        {
            if (otherTimes.Count > 0 && results.All(r => r.Outcome.Polarity == Polarity.Negative))
                results.Add((new Dictionary<string, string>(), Outcome.Unknown(otherTimes)));
            return results;
        }

        /// <summary>Object known, subject unknown: who has a dog, who chased the cat, what is an animal.</summary>
        private async Task<List<(Dictionary<string, string>, Outcome)>> BackwardAsync(RelationGoal goal, string to)
        {
            var unknown = goal.From;
            var otherTimes = new List<Proof>();
            var found = new SortedDictionary<string, List<Claim>>(StringComparer.Ordinal);
            void Add(string candidate, Claim claim)
            {
                if (!found.TryGetValue(candidate, out var claims)) found[candidate] = claims = new List<Claim>();
                claims.Add(claim);
            }

            if (goal.IsHierarchy)
            {
                if (goal.Operators.Count > 0) return new();
                foreach (var step in await SubtypesAsync(to))
                {
                    if (Placeholders.Contains(step.Node) || unknown.Type != null && await IsAAsync(step.Node, unknown.Type) == null) continue;
                    Add(step.Node, new Claim(new Proof(step.Path[0], step.Path.Count > 1 ? "subsumption" : "direct", Polarity.Positive),
                        Support(step.Path.Skip(1), "subsumption").ToList()));
                }
            }
            else
            {
                var targets = new List<Step> { new(to, 0, new List<SemanticEdge>()) };
                if (goal.Downward && await IsKindAsync(to)) targets.AddRange(await SubtypesAsync(to));
                foreach (var target in targets)
                {
                    foreach (var edge in await InAsync(target.Node, anyTime: true))
                    {
                        var type = RelationType.Parse(edge.Type);
                        if (!goal.Matches(type.Core)) continue;
                        var candidate = edge.FromNodeId;
                        if (IsStory(candidate) || Placeholders.Contains(candidate)) continue;
                        var typePath = unknown.Type == null ? new List<SemanticEdge>() : await IsAAsync(candidate, unknown.Type);
                        if (typePath == null) continue;
                        var polarity = Classify(type.Wrappers, goal.Operators);
                        if (polarity is null or Polarity.Reported) continue;
                        if (!await HoldsAsync(edge))
                        {
                            otherTimes.Add(new Proof(edge, "direct", Polarity.OtherTime));
                            continue;
                        }
                        Add(candidate, new Claim(new Proof(edge, target.Distance > 0 ? "instance-of" : "direct", polarity.Value),
                            Support(target.Path, "instance-of").Concat(Support(typePath, "type")).ToList(), type.Core));
                    }
                }
            }

            var results = new List<(Dictionary<string, string>, Outcome)>();
            foreach (var (candidate, claims) in found)
            {
                if (DecideLevels(claims.Select(c => (0, c)), new List<Proof>()) is { } outcome)
                    results.Add((new Dictionary<string, string> { [unknown.Id] = candidate }, outcome));
            }
            if (unknown.Type != null && !found.ContainsKey(unknown.Type) && await GroundAsync(goal, unknown.Type, to) is { Polarity: not null } kindOutcome)
                results.Add((new Dictionary<string, string> { [unknown.Id] = unknown.Type }, kindOutcome));
            return WithOtherTimes(results, otherTimes);
        }

        /// <summary>
        /// Events: stored stories with the asked event whose roles fit. An actor may be a kind the asked actor belongs
        /// to (birds can fly → Tweety can fly); the most specific actor level with evidence decides, as for relations.
        /// </summary>
        private async Task<List<(Dictionary<string, string>, Outcome)>> MatchStoryAsync(StoryGoal goal, Dictionary<string, string> bindings)
        {
            // Every actor level is kept, so stronger evidence about a kind can outweigh a weak claim about the individual
            var groups = new SortedDictionary<string, (Dictionary<string, string> Added, List<(int Level, Claim Claim)> Claims, List<Proof> Context)>(StringComparer.Ordinal);
            foreach (var eventEdge in (await InAsync(goal.Event)).Where(e => e.Type == "EVENT" && IsStory(e.FromNodeId)))
            {
                var operators = eventEdge.Metadata.TryGetValue("operators", out var ops)
                    ? ops.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    : Array.Empty<string>();
                var polarity = Classify(operators, goal.Operators);
                if (polarity == null) continue;
                var roleEdges = (await OutAsync(eventEdge.FromNodeId)).Where(e => StoryRoles.Contains(e.Type)).ToList();

                foreach (var match in await MatchRolesAsync(goal.Roles, 0, roleEdges, bindings, new Dictionary<string, string>(StringComparer.Ordinal), new List<Proof>(), 0))
                {
                    var key = string.Join("|", match.Added.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"{a.Key}={a.Value}"));
                    if (!groups.TryGetValue(key, out var group)) groups[key] = group = (match.Added, new List<(int Level, Claim Claim)>(), new List<Proof>());
                    var proof = new Proof(eventEdge, match.Level > 0 ? "inherited" : "story", polarity.Value);
                    if (polarity == Polarity.Reported)
                    {
                        group.Context.Add(proof);
                        continue;
                    }
                    group.Claims.Add((match.Level, new Claim(proof, match.Support)));
                }
            }

            return groups.Values
                .Select(g => (g.Added, DecideLevels(g.Claims, g.Context) ?? Outcome.Unknown(g.Context)))
                .ToList();
        }

        /// <summary>
        /// Attitudes: stored stories that say what the asked content says, then who was said to hold them so.
        ///   - knowing P is also thinking P (not the reverse);
        ///   - thinking not-P is taken as not thinking P, and knowing not-P as not knowing P (people are assumed not to
        ///     contradict themselves); saying or wanting not-P shows nothing either way;
        ///   - content in someone else's mind is not used: "Anna thinks that Dustin believes P" says nothing of Dustin.
        /// </summary>
        private async Task<List<(Dictionary<string, string>, Outcome)>> MatchAttitudeAsync(AttitudeGoal goal, Dictionary<string, string> bindings)
        {
            var groups = new SortedDictionary<string, (Dictionary<string, string> Added, List<(int Level, Claim Claim)> Claims, List<Proof> Context)>(StringComparer.Ordinal);
            var holder = Bound(goal.Holder, bindings);
            foreach (var eventEdge in await EventsAsync(goal.Content))
            {
                foreach (var (match, same) in await MatchContentAsync(goal.Content, eventEdge, bindings, new Dictionary<string, string>(StringComparer.Ordinal)))
                {
                    foreach (var edge in await InAsync(eventEdge.FromNodeId, anyTime: true))
                    {
                        var (operators, core) = SplitAttitude(edge.Type);
                        if (core != goal.Core && !(core == "KNOW" && goal.Core == "THINK" && !operators.Contains("NOT"))) continue;
                        if (holder != null ? edge.FromNodeId != holder : Placeholders.Contains(edge.FromNodeId)) continue;
                        if (holder == null && goal.Holder.Type != null && await IsAAsync(edge.FromNodeId, goal.Holder.Type) == null) continue;
                        var added = new Dictionary<string, string>(match.Added, StringComparer.Ordinal);
                        if (holder == null) added[goal.Holder.Id] = edge.FromNodeId;
                        var support = match.Support;
                        if (goal.Recipient != null)
                        {
                            var story = edge.Sources.Select(s => s.Provenance?.ParseNodeId).FirstOrDefault(id => id != null);
                            var roles = story == null ? new List<SemanticEdge>() : (await OutAsync(story)).ToList();
                            var to = (await MatchRolesAsync(new() { ("RECIPIENT", goal.Recipient) }, 0, roles, bindings, added, support, 0)).FirstOrDefault();
                            if (to == null) continue;
                            (added, support) = (to.Added, to.Support);
                        }

                        var polarity = Classify(operators, goal.Operators);
                        if (polarity == null) continue;
                        if (!same)
                        {
                            if (goal.Core is not ("KNOW" or "THINK") || polarity != Polarity.Positive) continue;
                            polarity = Polarity.Negative;
                        }
                        var key = string.Join("|", added.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"{a.Key}={a.Value}"));
                        if (!groups.TryGetValue(key, out var group)) groups[key] = group = (added, new List<(int Level, Claim Claim)>(), new List<Proof>());
                        var proof = new Proof(edge, !same ? "believes-otherwise" : core == goal.Core ? "direct" : "knows-so-thinks", polarity.Value);
                        if (polarity == Polarity.Reported) group.Context.Add(proof);
                        else if (!await HoldsAsync(edge)) group.Context.Add(proof with { Polarity = Polarity.OtherTime });
                        else group.Claims.Add((match.Level, new Claim(proof, support.Append(new Proof(eventEdge, "content", Polarity.Positive)).ToList(), core)));
                    }
                }
            }
            return groups.Values.Select(g => (g.Added, DecideLevels(g.Claims, g.Context) ?? Outcome.Unknown(g.Context))).ToList();
        }

        /// <summary>Stored events of the asked kind; owning, having and possessing are one (HAVE).</summary>
        private async Task<List<SemanticEdge>> EventsAsync(ContentPattern content)
        {
            var lemmas = content.Event is "have" or "own" or "possess" ? new[] { "have", "own", "possess" } : new[] { content.Event };
            var events = new List<SemanticEdge>();
            foreach (var lemma in lemmas) events.AddRange((await InAsync(lemma)).Where(e => e.Type == "EVENT" && IsStory(e.FromNodeId)));
            return events;
        }

        /// <summary>Whether a stored story says what the pattern says (Same) or its denial.</summary>
        private async Task<List<(RoleMatch Match, bool Same)>> MatchContentAsync(ContentPattern content, SemanticEdge eventEdge, Dictionary<string, string> bindings,
            Dictionary<string, string> added)
        {
            var results = new List<(RoleMatch, bool)>();
            var operators = eventEdge.Metadata.GetValueOrDefault("operators")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
            var negative = eventEdge.Metadata.GetValueOrDefault("polarity") == "negative";
            // Denied by something other than its own verb ("nobody", "it is not true that"): which part is denied is not recorded here
            if (operators.Contains("NOT") && !negative) return results;
            if (!content.Modality.SetEquals(operators.Where(o => o is "CAN" or "MAYBE"))) return results;

            var edges = (await OutAsync(eventEdge.FromNodeId)).ToList();
            bool Past(IEnumerable<SemanticEdge> of) => of.Any(e => e.Type == "BEFORE" && e.ToNodeId == "now");
            var above = (await InAsync(eventEdge.FromNodeId)).FirstOrDefault(e => e.Type == "CONTENT");
            var earlier = Past(edges) && (above == null || !Past(await OutAsync(above.FromNodeId)));
            if (earlier != content.Earlier) return results;

            foreach (var match in await MatchRolesAsync(content.Roles, 0, edges.Where(e => StoryRoles.Contains(e.Type)).ToList(), bindings, added, new List<Proof>(), 0))
            {
                if (match.Level > 0) continue; // about a kind: not the content that was held
                if (content.Inner == null)
                {
                    results.Add((match, negative == content.Negative));
                    continue;
                }
                foreach (var link in edges.Where(e => e.Type == "CONTENT"))
                {
                    var inner = (await OutAsync(link.ToNodeId)).FirstOrDefault(e => e.Type == "EVENT");
                    if (inner == null || !(await EventsAsync(content.Inner)).Any(e => e.Id == inner.Id)) continue;
                    foreach (var (below, same) in await MatchContentAsync(content.Inner, inner, bindings, match.Added))
                    {
                        // Only the very same nested content counts; the opposite of a nested belief is not worked out
                        if (same && negative == content.Negative) results.Add((below with { Support = match.Support.Concat(below.Support).ToList() }, true));
                    }
                }
            }
            return results;
        }

        private async Task<List<RoleMatch>> MatchRolesAsync(List<(string Role, Term Term)> roles, int index, List<SemanticEdge> roleEdges,
            Dictionary<string, string> bindings, Dictionary<string, string> added, List<Proof> support, int level)
        {
            if (index == roles.Count) return new List<RoleMatch> { new(new Dictionary<string, string>(added, StringComparer.Ordinal), support.ToList(), level) };

            var (role, term) = roles[index];
            var edges = roleEdges.Where(e => e.Type == role).ToList();
            var results = new List<RoleMatch>();
            var bound = term.IsVar ? added.GetValueOrDefault(term.Id) ?? bindings.GetValueOrDefault(term.Id) : term.Id;

            if (bound != null)
            {
                (SemanticEdge Edge, List<SemanticEdge> Path, int Level, string Rule)? best = null;
                foreach (var edge in edges)
                {
                    if (edge.ToNodeId == bound)
                    {
                        best = (edge, new List<SemanticEdge>(), 0, "story");
                        break;
                    }
                    if (role == "ACTOR" && await IsAAsync(bound, edge.ToNodeId) is { Count: > 0 } up)
                    {
                        if (best == null || up.Count < best.Value.Level) best = (edge, up, up.Count, "type");
                    }
                    else if (role != "ACTOR" && best == null && await IsKindAsync(bound) && await IsAAsync(edge.ToNodeId, bound) is { Count: > 0 } down)
                    {
                        best = (edge, down, 0, "instance-of");
                    }
                }
                if (best == null) return results;
                var next = support.Append(new Proof(best.Value.Edge, "story", Polarity.Positive)).Concat(Support(best.Value.Path, best.Value.Rule)).ToList();
                return await MatchRolesAsync(roles, index + 1, roleEdges, bindings, added, next, Math.Max(level, best.Value.Level));
            }

            foreach (var edge in edges)
            {
                var candidate = edge.ToNodeId;
                if (IsStory(candidate) || Placeholders.Contains(candidate)) continue;
                var typePath = term.Type == null ? new List<SemanticEdge>() : await IsAAsync(candidate, term.Type);
                if (typePath == null) continue;
                var nextAdded = new Dictionary<string, string>(added, StringComparer.Ordinal) { [term.Id] = candidate };
                var nextSupport = support.Append(new Proof(edge, "story", Polarity.Positive)).Concat(Support(typePath, "type")).ToList();
                results.AddRange(await MatchRolesAsync(roles, index + 1, roleEdges, bindings, nextAdded, nextSupport, level));
            }
            return results;
        }

        // ------------------------------------------------------------------ graph

        private async Task<IReadOnlyList<SemanticEdge>> EdgesAsync(string node)
        {
            if (!_edges.TryGetValue(node, out var edges)) _edges[node] = edges = await _repository.GetEdgesForNodeAsync(node);
            return edges;
        }

        /// <param name="anyTime">Also edges that say nothing about the time asked about; the caller must check HoldsAsync.</param>
        private async Task<IEnumerable<SemanticEdge>> OutAsync(string node, bool anyTime = false) =>
            await HoldingAsync((await EdgesAsync(node)).Where(e => e.FromNodeId == node && Asserted(e)), anyTime);

        private async Task<IEnumerable<SemanticEdge>> InAsync(string node, bool anyTime = false) =>
            await HoldingAsync((await EdgesAsync(node)).Where(e => e.ToNodeId == node && Asserted(e)), anyTime);

        private async Task<IEnumerable<SemanticEdge>> HoldingAsync(IEnumerable<SemanticEdge> edges, bool anyTime)
        {
            if (anyTime) return edges;
            var holding = new List<SemanticEdge>();
            foreach (var edge in edges)
                if (!FactTimeline.IsState(RelationType.Parse(edge.Type).Core) || await HoldsAsync(edge)) holding.Add(edge);
            return holding;
        }

        private async Task<SemanticNode?> NodeAsync(string id)
        {
            if (!_nodes.TryGetValue(id, out var node)) _nodes[id] = node = await _repository.GetNodeAsync(id);
            return node;
        }

        private async Task<bool> IsKindAsync(string id)
        {
            if (IsStory(id) || id.Contains('#')) return false;
            var node = await NodeAsync(id);
            return node == null || node.Scope == EdgeScope.Typical;
        }

        private static bool IsPlainHierarchy(SemanticEdge edge)
        {
            var type = RelationType.Parse(edge.Type);
            return Hierarchy.Contains(type.Core) && Classify(type.Wrappers, Array.Empty<string>()) == Polarity.Positive;
        }

        /// <summary>The thing itself, then every kind above it, nearest first.</summary>
        private async Task<List<Step>> LevelsAsync(string node) =>
            new List<Step> { new(node, 0, new List<SemanticEdge>()) }.Concat(await SupertypesAsync(node)).ToList();

        private async Task<List<Step>> MembersAsync(string kind) =>
            new List<Step> { new(kind, 0, new List<SemanticEdge>()) }.Concat(await SubtypesAsync(kind)).ToList();

        private Task<List<Step>> SupertypesAsync(string node) => ClosureAsync(node, _supertypes, outgoing: true, IsPlainHierarchy);

        private Task<List<Step>> SubtypesAsync(string kind) => ClosureAsync(kind, _subtypes, outgoing: false, IsPlainHierarchy);

        private async Task<List<Step>> ContainersAsync(string place)
        {
            // Whoever lives in Austin lives in Texas because of where Austin is, not where it lives
            var asked = _lens;
            _lens = asked with { Living = false, Earlier = false, Latest = false };
            var containers = await ClosureAsync(place, _containers, outgoing: true, e => RelationType.Parse(e.Type) is { Core: "INSIDE" } t && Classify(t.Wrappers, Array.Empty<string>()) == Polarity.Positive);
            _lens = asked;
            return containers;
        }

        /// <summary>Breadth-first closure over asserted edges; each step's path runs upward (from the lower node to the higher).</summary>
        private async Task<List<Step>> ClosureAsync(string start, Dictionary<(string Node, TimeLens Lens), List<Step>> cache, bool outgoing, Func<SemanticEdge, bool> follow)
        {
            if (cache.TryGetValue((start, _lens), out var cached)) return cached;
            var result = new List<Step>();
            var seen = new HashSet<string>(StringComparer.Ordinal) { start };
            var frontier = new List<Step> { new(start, 0, new List<SemanticEdge>()) };
            while (frontier.Count > 0 && result.Count < MaxClosure)
            {
                var next = new List<Step>();
                foreach (var step in frontier.Where(s => s.Distance < MaxDepth))
                {
                    foreach (var edge in outgoing ? await OutAsync(step.Node) : await InAsync(step.Node))
                    {
                        var other = outgoing ? edge.ToNodeId : edge.FromNodeId;
                        if (!follow(edge) || IsStory(other) || !seen.Add(other)) continue;
                        var path = outgoing ? step.Path.Append(edge).ToList() : step.Path.Prepend(edge).ToList();
                        var reached = new Step(other, step.Distance + 1, path);
                        result.Add(reached);
                        next.Add(reached);
                    }
                }
                frontier = next;
            }
            cache[(start, _lens)] = result;
            return result;
        }

        private async Task<List<SemanticEdge>?> IsAAsync(string node, string kind) =>
            node == kind ? new List<SemanticEdge>() : (await SupertypesAsync(node)).FirstOrDefault(s => s.Node == kind)?.Path;

        // ------------------------------------------------------------------ rendering

        private async Task<string> NameAsync(string id)
        {
            if (_labels.TryGetValue(id, out var label)) return label;
            var name = (await NodeAsync(id))?.Name is { Length: > 0 } known ? known : id;
            return _labels[id] = await NodeAsync(id) is { Scope: EdgeScope.Instance } ? await Identities.LabelAsync(_repository, id, name) : name;
        }

        private readonly Dictionary<string, string> _labels = new(StringComparer.Ordinal);

        /// <summary>A node as an answer: referents carry their descriptors ("brown hair"), so they can be told apart.</summary>
        private async Task<string> DescribeAsync(string id)
        {
            var name = await NameAsync(id);
            if (!id.Contains('#') || Identities.IsName(name)) return name;
            var descriptors = new List<string>();
            foreach (var edge in (await OutAsync(id)).Where(e => e.Type == "DESCRIPTOR").Take(3)) descriptors.Add(await NameAsync(edge.ToNodeId));
            return string.Join(" ", descriptors.Append(name));
        }

        /// <summary>"cat bite Rex", "dog not be happy": a story by its roles.</summary>
        private async Task<string> DescribeStoryAsync(string story, bool plain = false)
        {
            var edges = (await OutAsync(story)).ToList();
            async Task<string> Role(string role)
            {
                // One at a time: the session's caches are not shared between concurrent lookups
                var names = new List<string>();
                foreach (var edge in edges.Where(e => e.Type == role)) names.Add(await DescribeAsync(edge.ToNodeId));
                return string.Join(" and ", names);
            }
            var eventEdge = edges.FirstOrDefault(e => e.Type == "EVENT");
            var operators = eventEdge?.Metadata.GetValueOrDefault("operators")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                ?? Array.Empty<string>();
            var words = new List<string>();
            foreach (var op in operators)
            {
                if (plain && Reported.Contains(op)) continue;
                if (op == "NOT" && operators.Contains("CAN")) continue;
                words.Add(op == "CAN" && operators.Contains("NOT") ? "cannot" : op.ToLowerInvariant());
            }
            if (eventEdge != null) words.Add(await NameAsync(eventEdge.ToNodeId));
            var parts = new[] { await Role("ACTOR"), string.Join(" ", words), await Role("OBJECT"), await Role("ATTRIBUTE"), await Role("LOCATION") };
            var said = string.Join(" ", parts.Where(p => p.Length > 0));
            return edges.FirstOrDefault(e => e.Type == "CONTENT") is { } content && content.ToNodeId != story
                ? $"{said}: {await DescribeStoryAsync(content.ToNodeId, plain)}" : said;
        }

        private async Task<List<AnswerEvidence>> RenderAsync(IEnumerable<Proof> proofs)
        {
            var rendered = new List<AnswerEvidence>();
            foreach (var proof in proofs.DistinctBy(p => p.Edge.Id))
            {
                var edge = proof.Edge;
                rendered.Add(new AnswerEvidence
                {
                    Line = $"{edge.Type}: {{{await NameAsync(edge.FromNodeId)}, {await NameAsync(edge.ToNodeId)}}}",
                    EdgeId = edge.Id,
                    FromNodeId = edge.FromNodeId,
                    Type = edge.Type,
                    ToNodeId = edge.ToNodeId,
                    Rule = proof.Rule,
                    Polarity = Lower(proof.Polarity),
                    Confidence = edge.Confidence,
                    Sources = edge.Sources.Select(s => s.SourceId).Distinct().ToList(),
                    When = FactTimeline.Describe(edge, await HistoryAsync(edge.FromNodeId), Weak, _living),
                    Assertions = edge.Sources.Select(s => new AnswerAssertion
                    {
                        Source = s.SourceId, Sentence = s.RawText, RecordedAt = s.Timestamp, SentenceId = s.Provenance?.SentenceId ?? string.Empty,
                        Script = s.Provenance?.ScriptId ?? string.Empty, When = s.Provenance?.When?.ToString(), ChosenBy = s.Provenance?.ChosenBy, Document = s.Provenance?.DocumentTitle
                    }).ToList(),
                    Note = edge.Type == "EVENT" && IsStory(edge.FromNodeId) ? await DescribeStoryAsync(edge.FromNodeId)
                        : IsStory(edge.ToNodeId) && SplitAttitude(edge.Type) is var (operators, attitude) && Attitudes.Contains(attitude)
                            ? $"{await NameAsync(edge.FromNodeId)} {(operators.Any(Reported.Contains) ? "reportedly " : "")}{string.Join(" ", operators.Where(o => !Reported.Contains(o)).Append(attitude)).ToLowerInvariant()}: {await DescribeStoryAsync(edge.ToNodeId, plain: true)}"
                        : null
                });
            }
            return rendered;
        }
    }
}

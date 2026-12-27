using System.Collections.Concurrent;

namespace PrimeForge;

/// <summary>Keeps one DiscourseContext per conversation so referents carry across messages.</summary>
public class DiscourseStore
{
    private readonly ConcurrentDictionary<string, DiscourseContext> _contexts = new(StringComparer.Ordinal);

    /// <param name="run">
    /// This process's mark on discourse ids ("dog#chat-7~k3f9a.1", "story:doc:penguin-1~k3f9a.s4"). Counters start
    /// over with every process, so a graph that outlives it (a file, Neo4j) would otherwise meet "dog#chat-7.1" again
    /// and take a new dog for an old one. Empty keeps ids plain (tests).
    /// </param>
    public DiscourseStore(string run = "") => Run = run;

    public string Run { get; }

    /// <summary>A short random mark for one run of the app.</summary>
    public static string NewRun() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();

    /// <summary>The discourse id as this run writes it.</summary>
    public string Scoped(string discourseId) => Run.Length == 0 ? discourseId : $"{discourseId}~{Run}";

    public DiscourseContext GetOrCreate(string conversationId) => _contexts.GetOrAdd(conversationId, id => new DiscourseContext(Scoped(id)));

    public DiscourseContext? ByDiscourseId(string discourseId) => _contexts.Values.FirstOrDefault(c => c.DiscourseId == discourseId);

    public void Each(Action<DiscourseContext> change)
    {
        foreach (var context in _contexts.Values) change(context);
    }

    public DiscourseContext? Find(string conversationId) => _contexts.TryGetValue(conversationId, out var context) ? context : null;
}

public class ReadingService : IReadingService
{
    private readonly INormalizer _normalizer;
    private readonly ISyntaxParser _parser;
    private readonly IRgTreeBuilder _rgTreeBuilder;
    private readonly ISemanticCompiler _compiler;
    private readonly ISemanticGraphService _graph;
    private readonly DiscourseStore _discourses;
    private readonly ReinforcementConfig _config;
    private readonly InterpretationStore _interpretations;
    private readonly IClock _clock;
    private readonly IdentityService? _identities;

    /// <summary>Past this many readings a sentence is held whole rather than sorted out.</summary>
    private const int MaxVariants = 24;

    public ReadingService(INormalizer normalizer, ISyntaxParser parser, IRgTreeBuilder rgTreeBuilder, ISemanticCompiler compiler,
        ISemanticGraphService graph, DiscourseStore discourses, ReinforcementConfig config,
        InterpretationStore? interpretations = null, IClock? clock = null, IdentityService? identities = null)
    {
        _identities = identities;
        _interpretations = interpretations ?? new InterpretationStore();
        _clock = clock ?? new SystemClock();
        _normalizer = normalizer;
        _parser = parser;
        _rgTreeBuilder = rgTreeBuilder;
        _compiler = compiler;
        _graph = graph;
        _discourses = discourses;
        _config = config;
    }

    public ReadResult Compile(string text, DiscourseContext discourse)
    {
        var result = new ReadResult { DiscourseId = discourse.DiscourseId };
        foreach (var tree in _parser.ParseSentences(_normalizer.Normalize(text)))
        {
            tree.Features["sentenceId"] = discourse.NextSentenceId();
            result.Sentences.Add(ReadSentence(tree, discourse, null));
        }
        return result;
    }

    public async Task<ReadResult> CompileAsync(string text, DiscourseContext discourse)
    {
        if (_identities == null) return Compile(text, discourse);
        discourse.Focus.Resize(_config.FocusCapacity);
        var result = new ReadResult { DiscourseId = discourse.DiscourseId };
        foreach (var tree in _parser.ParseSentences(_normalizer.Normalize(text)))
        {
            tree.Features["sentenceId"] = discourse.NextSentenceId();
            // Sentence by sentence: whom a name means can hang on what the sentence before put in focus
            result.Sentences.Add(ReadSentence(tree, discourse, await _identities.DecideAsync(_rgTreeBuilder.Build(tree), discourse)));
        }
        return result;
    }

    private SentenceReading ReadSentence(SyntaxTreeNode tree, DiscourseContext discourse, IReadOnlyDictionary<string, NameDecision>? names)
    {
        var before = discourse.Snapshot();
        var rgTree = _rgTreeBuilder.Build(tree);
        var pass = discourse.Pass = new ReadingPass { Names = names ?? new Dictionary<string, NameDecision>() };
        var semantic = _compiler.Compile(rgTree, discourse);
        discourse.Pass = null;
        var sentence = new SentenceReading
        {
            SentenceId = tree.Feature("sentenceId"),
            Text = tree.Feature("text"),
            SyntaxTree = tree.ToString(),
            RgTree = rgTree,
            Result = semantic,
            Settled = semantic,
            Choices = pass.Choices,
            Unread = tree.Feature("unread").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList()
        };
        if (pass.Choices.Any(c => c.Status == ChoiceStatuses.Open)) ReadEveryWay(sentence, tree, before, discourse, pass);
        foreach (var assumed in pass.Choices.Where(c => c.Assumed))
            foreach (var fact in sentence.Settled.Triples.Concat(sentence.Interpretation?.Variants.SelectMany(v => v.Facts) ?? Enumerable.Empty<TripleFact>())
                .Where(t => t.ResolvedSubjectId == assumed.Chosen || t.ResolvedObjectId == assumed.Chosen))
                fact.Provenance.Assumed = $"{assumed.Words}: {assumed.Rule}";
        if (rgTree.Mood != "interrogative")
            discourse.Note(sentence.Settled.Triples.Where(t => !t.IsStoryEdge && t.Metadata.GetValueOrDefault("lexical") != "true")
                .Select(t => new SaidFact(t.ResolvedSubjectId, t.Type, t.ResolvedObjectId)));
        sentence.StoryStorage = sentence.Settled.ToStoryStorage();
        return sentence;
    }

    /// <summary>
    /// Compiles the sentence once for each way its open choices can be taken. What all of them say is settled; the rest is
    /// kept per reading. When they all say the same, there was nothing to choose.
    /// </summary>
    private void ReadEveryWay(SentenceReading sentence, SyntaxTreeNode tree, DiscourseContext before, DiscourseContext discourse, ReadingPass first)
    {
        var interpretation = new Interpretation { Id = sentence.SentenceId, Sentence = sentence.Text };
        var contexts = new List<DiscourseContext>();
        var choices = new Dictionary<string, Choice>(StringComparer.Ordinal);

        void Explore(Dictionary<string, string> selection)
        {
            if (interpretation.Variants.Count >= MaxVariants)
            {
                interpretation.TooMany = true;
                return;
            }
            var context = before.Snapshot();
            context.CountFrom(discourse);
            context.Pass = new ReadingPass(selection, first.ReferentIds) { Names = first.Names };
            var semantic = _compiler.Compile(_rgTreeBuilder.Build(tree), context);
            discourse.CountFrom(context);
            var open = context.Pass.Choices.Where(c => c.Status == ChoiceStatuses.Open).ToList();
            foreach (var choice in open)
            {
                if (!choices.TryGetValue(choice.Id, out var known)) choices[choice.Id] = choice;
                else known.Options.AddRange(choice.Options.Where(o => known.Options.All(k => k.Id != o.Id)));
            }
            if (open.FirstOrDefault(c => !selection.ContainsKey(c.Id)) is not { } next)
            {
                interpretation.Variants.Add(new SentenceVariant { Selection = selection, Result = semantic });
                contexts.Add(context);
                return;
            }
            foreach (var option in next.Options) Explore(new Dictionary<string, string>(selection) { [next.Id] = option.Id });
        }
        Explore(new Dictionary<string, string>());

        // The first pass met every choice at its first guess; the variants start with the same one
        interpretation.Choices = choices.Values.ToList();
        foreach (var choice in interpretation.Choices) choice.Chosen = choice.Options[0].Id;
        var all = interpretation.Variants.Select(v => v.Result.Triples).ToList();
        var common = interpretation.TooMany ? new List<TripleFact>() : Interpretation.Common(all);
        var settled = common.Select(Interpretation.Key).ToHashSet();
        foreach (var variant in interpretation.Variants)
            variant.Facts = variant.Result.Triples.Where(t => !settled.Contains(Interpretation.Key(t))).ToList();
        if (interpretation.Variants.All(v => v.Facts.Count == 0))
        {
            foreach (var choice in sentence.Choices.Where(c => c.Status == ChoiceStatuses.Open))
                (choice.Status, choice.Rule) = (ChoiceStatuses.Rule, "every reading says the same");
            return;
        }

        // "Anna told Maria that her dog is old": whose dog it is stays open for the next sentence too
        foreach (var key in discourse.PossessedReferents.Keys.Where(k => !before.PossessedReferents.ContainsKey(k)
            && contexts.Any(c => !c.PossessedReferents.ContainsKey(k))).ToList())
            discourse.PossessedReferents.Remove(key);

        sentence.Interpretation = interpretation;
        sentence.Settled = new SemanticResult { Triples = common, Story = sentence.Result.Story, Stories = sentence.Result.Stories, Pronouns = sentence.Result.Pronouns };
    }

    public async Task<ReadResult> ReadAsync(ReadRequest request)
    {
        var discourse = Conversation(request.ConversationId, request.SpeakerId ?? request.SourceId, request.AddresseeId);
        var result = await CompileAsync(request.Text, discourse);
        var reliability = request.Reliability ?? _config.ReliabilityFor(request.Role);
        foreach (var sentence in result.Sentences)
        {
            var outcome = await WriteAsync(sentence, request.SourceId, reliability);
            result.AssertedEdgeIds.AddRange(outcome.Asserted.Select(a => a.Edge.Id));
            result.CoOccurredEdgeIds.AddRange(outcome.CoOccurred.Select(a => a.Edge.Id));
        }
        return result;
    }

    public DiscourseContext NewDiscourse(string discourseId, string speakerId) => new(_discourses.Scoped(discourseId), speakerId);

    public DiscourseContext Conversation(string? conversationId, string speakerId, string? addresseeId = null)
    {
        // A conversation id at the API boundary is the only source of non-determinism; everything below is a pure function of it
        var discourse = _discourses.GetOrCreate(conversationId ?? Guid.NewGuid().ToString("N")[..12]);
        discourse.SpeakerId = speakerId;
        if (addresseeId != null) discourse.AddresseeId = addresseeId;
        // A caller that names the parties sets these after; nobody inherits the last caller's names
        (discourse.SpeakerName, discourse.AddresseeName) = ("I", "you");
        return discourse;
    }

    public async Task<SemanticResultReinforcement> WriteAsync(SentenceReading sentence, string sourceId, double reliability, DocumentRef? document = null)
    {
        var outcome = await _graph.ApplySemanticResultAsync(sentence.Settled, sourceId, sentence.Text, reliability, document);
        if (sentence.Interpretation is { } open)
        {
            (open.SourceId, open.Reliability, open.Document, open.RecordedAt) = (sourceId, reliability, document, _clock.UtcNow);
            _interpretations.Save(open);
        }
        return outcome;
    }
}

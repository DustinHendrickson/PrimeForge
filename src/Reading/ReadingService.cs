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

    public ReadingService(INormalizer normalizer, ISyntaxParser parser, IRgTreeBuilder rgTreeBuilder, ISemanticCompiler compiler,
        ISemanticGraphService graph, DiscourseStore discourses, ReinforcementConfig config)
    {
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
            var sentenceId = discourse.NextSentenceId();
            tree.Features["sentenceId"] = sentenceId;
            var rgTree = _rgTreeBuilder.Build(tree);
            var semantic = _compiler.Compile(rgTree, discourse);
            result.Sentences.Add(new SentenceReading
            {
                SentenceId = sentenceId,
                Text = tree.Feature("text"),
                SyntaxTree = tree.ToString(),
                RgTree = rgTree,
                Result = semantic,
                StoryStorage = semantic.ToStoryStorage()
            });
        }
        return result;
    }

    public async Task<ReadResult> ReadAsync(ReadRequest request)
    {
        var discourse = Conversation(request.ConversationId, request.SpeakerId ?? request.SourceId, request.AddresseeId);
        var result = Compile(request.Text, discourse);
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

    public Task<SemanticResultReinforcement> WriteAsync(SentenceReading sentence, string sourceId, double reliability, DocumentRef? document = null) =>
        _graph.ApplySemanticResultAsync(sentence.Result, sourceId, sentence.Text, reliability, document);
}

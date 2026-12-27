namespace PrimeForge.Tests;

/// <summary>
/// The whole stack (normalizer → parser → RG Tree → Prime Scripts → reinforcement) over a local graph with a manual
/// clock. Sentences are read as text, exactly as the API reads them. The graph is in memory, or an in-memory SQLite
/// database when PRIMEFORGE_TEST_STORE=sqlite (to run every test against the SQLite store).
/// </summary>
public class TestGraph
{
    public static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <param name="scripts">A repository of its own, for tests that add or remove molecules (the default is shared).</param>
    /// <param name="store">The graph to use, given the engine (default: see the class summary).</param>
    /// <param name="run">This "process"'s mark on discourse ids (empty keeps them plain: dog#t.1).</param>
    public TestGraph(ReinforcementConfig? config = null, PrimeScriptRepository? scripts = null,
        Func<ReinforcementEngine, ILocalGraph>? store = null, string run = "")
    {
        Config = config ?? new ReinforcementConfig();
        Clock = new ManualClock(Start);
        Engine = new ReinforcementEngine(Config, Clock);
        Repository = store?.Invoke(Engine) ?? DefaultStore(Engine);
        Service = new SemanticGraphService(Repository, Engine, Clock, Config);
        Activation = new SpreadingActivationEngine(Repository, Engine, Config);
        Scripts = scripts ?? Shared.Scripts;
        Compiler = new SemanticCompiler(new ScriptEngine(Clock, Scripts), Scripts);
        Discourses = new DiscourseStore(run);
        Interpretations = new InterpretationStore();
        Interpreter = new InterpretationService(Interpretations, Service, Repository, Clock, Discourses);
        Identity = new IdentityService(Repository, Service, Discourses, Interpretations);
        Reading = new ReadingService(new Normalizer(), new SyntaxParser(new Tokenizer()), new RgTreeBuilder(), Compiler, Service,
            Discourses, Config, Interpretations, Clock, Identity);
        Answerer = new QuestionAnswerer(Reading, Discourses, Repository, Service, Clock, Config, Interpretations);
        Query = new QueryService(Repository, Activation, Service, Reading, Engine);
        Sidecar = new SidecarService(Reading, Answerer, Query, Service, Config, Clock);
    }

    public ReinforcementConfig Config { get; }
    public ManualClock Clock { get; }
    public ReinforcementEngine Engine { get; }
    public ILocalGraph Repository { get; }
    public SemanticGraphService Service { get; }
    public SpreadingActivationEngine Activation { get; }
    public PrimeScriptRepository Scripts { get; }
    public SemanticCompiler Compiler { get; }
    public ReadingService Reading { get; }
    public DiscourseStore Discourses { get; }
    public InterpretationStore Interpretations { get; }
    public InterpretationService Interpreter { get; }
    public IdentityService Identity { get; }
    public QuestionAnswerer Answerer { get; }
    public QueryService Query { get; }
    public SidecarService Sidecar { get; }

    /// <summary>Reads text into the graph as one conversation ("t"), so referents carry across calls.</summary>
    public Task<ReadResult> Say(string text, string sourceId = "alice", double? reliability = null, string role = "user") =>
        Reading.ReadAsync(new ReadRequest { Text = text, SourceId = sourceId, Reliability = reliability, Role = role, ConversationId = "t" });

    /// <summary>Asks one question inside conversation "t" (so pronouns resolve against what was said) and returns its answer.</summary>
    public async Task<Answer> Ask(string question, bool reinforce = false) =>
        Xunit.Assert.Single((await Answerer.AskAsync(new AskRequest { Question = question, ConversationId = "t", Reinforce = reinforce })).Answers);

    /// <summary>Compiles text without writing to the graph.</summary>
    public ReadResult Compile(string text, string discourseId = "ex") => Reading.Compile(text, new DiscourseContext(discourseId));

    /// <summary>Finds an edge by type and node names (names, not ids, so referents like dog#t.1 can be found as "dog").</summary>
    public async Task<SemanticEdge?> Edge(string fromName, string type, string toName)
    {
        foreach (var edge in Repository.AllEdges().Where(e => e.Type == type))
        {
            if (await HasName(edge.FromNodeId, fromName) && await HasName(edge.ToNodeId, toName)) return edge;
        }
        return null;
    }

    public async Task<SemanticEdge> RequiredEdge(string fromName, string type, string toName) =>
        await Edge(fromName, type, toName)
        ?? throw new Xunit.Sdk.XunitException($"Missing edge {fromName} {type} {toName}. Edges:\n" + string.Join("\n", Repository.AllEdges().Select(e => e.Id)));

    private async Task<bool> HasName(string nodeId, string name)
    {
        if (string.Equals(nodeId, SemanticNode.BuildId(name), StringComparison.Ordinal)) return true;
        var node = await Repository.GetNodeAsync(nodeId);
        return node != null && string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    private static ILocalGraph DefaultStore(ReinforcementEngine engine) =>
        string.Equals(Environment.GetEnvironmentVariable("PRIMEFORGE_TEST_STORE"), "sqlite", StringComparison.OrdinalIgnoreCase)
            ? new SqliteSemanticEdgeRepository(engine, ":memory:")
            : new InMemorySemanticEdgeRepository(engine);

    private static class Shared
    {
        public static readonly PrimeScriptRepository Scripts = new();
    }
}

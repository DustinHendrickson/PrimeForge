using Neo4j.Driver;
using Xunit;

namespace PrimeForge.Tests.Integration;

/// <summary>Runs only when PRIMEFORGE_NEO4J_URI (and optionally _USER / _PASSWORD) point at a disposable Neo4j 5 database.</summary>
public sealed class Neo4jFactAttribute : FactAttribute
{
    public Neo4jFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PRIMEFORGE_NEO4J_URI")))
            Skip = "Set PRIMEFORGE_NEO4J_URI to run Neo4j integration tests.";
    }
}

[Trait("Category", "Integration")]
public class Neo4jSemanticEdgeRepositoryTests : IAsyncLifetime
{
    private const string Prefix = "itest-";
    private IDriver? _driver;

    public Task InitializeAsync()
    {
        var uri = Environment.GetEnvironmentVariable("PRIMEFORGE_NEO4J_URI");
        if (!string.IsNullOrEmpty(uri))
        {
            _driver = GraphDatabase.Driver(uri, AuthTokens.Basic(
                Environment.GetEnvironmentVariable("PRIMEFORGE_NEO4J_USER") ?? "neo4j",
                Environment.GetEnvironmentVariable("PRIMEFORGE_NEO4J_PASSWORD") ?? "password"));
        }
        return CleanUp();
    }

    public async Task DisposeAsync()
    {
        await CleanUp();
        if (_driver != null) await _driver.DisposeAsync();
    }

    [Neo4jFact]
    public async Task UpsertAndReinforce_MatchesInMemorySemantics()
    {
        var config = new ReinforcementConfig { MaxAccessHistory = 3 };
        var clock = new ManualClock(TestGraph.Start);
        var engine = new ReinforcementEngine(config, clock);
        var neo4j = new Neo4jSemanticEdgeRepository(_driver!, engine, config, clock);
        var memory = new InMemorySemanticEdgeRepository(engine);
        await neo4j.EnsureSchemaAsync();

        var from = new SemanticNode { Id = Prefix + "sundance", Name = "Sundance", Scope = EdgeScope.Instance };
        var to = new SemanticNode { Id = Prefix + "dog", Name = "dog", Scope = EdgeScope.Typical };
        var events = new (ReinforcementSignal Signal, string SourceId, double Reliability)[]
        {
            (ReinforcementSignal.Assertion, "alice", 0.6),
            (ReinforcementSignal.Assertion, "alice", 0.7),
            (ReinforcementSignal.CoOccurrence, "alice", 0),
            (ReinforcementSignal.Assertion, "bob", 0.5),
            (ReinforcementSignal.SuccessfulUse, "query", 0)
        };

        SemanticEdge? fromNeo4j = null, fromMemory = null;
        foreach (var (signal, sourceId, reliability) in events)
        {
            var source = new EdgeSource { SourceId = sourceId, RawText = "Sundance is a dog", Timestamp = clock.UtcNow, Reliability = reliability };
            var request = new EdgeUpsertRequest
            {
                From = from, To = to, Type = "IS", Scope = EdgeScope.Instance,
                Access = engine.CreateAccess(signal, source), Source = source
            };
            fromNeo4j = await neo4j.UpsertAndReinforceAsync(request);
            fromMemory = await memory.UpsertAndReinforceAsync(request);
            clock.Advance(TimeSpan.FromHours(3));
        }

        Assert.Equal(fromMemory!.ReinforcementCount, fromNeo4j!.ReinforcementCount);
        Assert.Equal(fromMemory.Confidence, fromNeo4j.Confidence, 9);
        Assert.Equal(fromMemory.AccessHistory.Count, fromNeo4j.AccessHistory.Count);
        Assert.Equal(fromMemory.EvictedAccessCount, fromNeo4j.EvictedAccessCount);
        Assert.Equal(fromMemory.Sources.Count, fromNeo4j.Sources.Count);

        // Cypher's lazily computed activation agrees with the C# engine
        var strongest = Assert.Single(await neo4j.GetStrongestAssociationsAsync(from.Id, 5));
        Assert.Equal(engine.GetStrength(fromMemory).Activation, strongest.Activation, 6);

        var about = Assert.Single(await neo4j.GetKnowledgeAboutAsync(from.Id));
        Assert.Equal(new[] { "alice", "alice", "bob" }, about.Edge.Sources.Select(s => s.SourceId));
    }

    private async Task CleanUp()
    {
        if (_driver == null) return;
        await using var session = _driver.AsyncSession();
        await session.ExecuteWriteAsync(async tx => await (await tx.RunAsync(
            "MATCH (c:Concept) WHERE c.id STARTS WITH $prefix DETACH DELETE c", new { prefix = Prefix })).ConsumeAsync());
    }
}

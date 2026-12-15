using Microsoft.Data.Sqlite;
using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>The graph in a SQLite file: the same answers as the in-memory graph, kept across restarts.</summary>
public class SqliteGraphTests : IDisposable
{
    private const string Text = "Penguins are birds. Penguins eat fish. Pingu is a penguin. Pingu has a red hat. A dog barked at Pingu.";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "primeforge-tests", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _open = new();

    private string GraphFile => Path.Combine(_folder, "graph.db");

    public void Dispose()
    {
        foreach (var store in _open) store.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder is harmless
        }
    }

    /// <summary>A store on this test's file, closed when the test ends.</summary>
    private Func<ReinforcementEngine, ILocalGraph> OnFile() => engine =>
    {
        var store = new SqliteSemanticEdgeRepository(engine, GraphFile);
        _open.Add(store);
        return store;
    };

    [Fact]
    public async Task Sqlite_ReadsExactlyAsTheInMemoryGraphDoes()
    {
        var memory = new TestGraph(store: engine => new InMemorySemanticEdgeRepository(engine));
        var sqlite = new TestGraph(store: OnFile());
        foreach (var g in new[] { memory, sqlite })
        {
            await g.Say(Text);
            g.Clock.Advance(TimeSpan.FromHours(2));
            await g.Say("Pingu can swim.", sourceId: "bob");
            await g.Ask("Does Pingu eat fish?", reinforce: true);
        }

        Assert.Equal(Summary(memory.Repository.AllEdges()), Summary(sqlite.Repository.AllEdges()));
        Assert.Equal(Facts(await memory.Repository.GetRecentFactsAsync(25)), Facts(await sqlite.Repository.GetRecentFactsAsync(25)));
        Assert.Equal(Facts(await memory.Repository.GetKnowledgeAboutAsync("pingu")), Facts(await sqlite.Repository.GetKnowledgeAboutAsync("pingu")));
        Assert.Equal(Facts(await memory.Repository.GetStrongestAssociationsAsync("penguin", 5)),
            Facts(await sqlite.Repository.GetStrongestAssociationsAsync("penguin", 5)));
        Assert.Equal(Facts(await memory.Repository.GetHighStrengthLowConfidenceAsync(0, 0.9, 10)),
            Facts(await sqlite.Repository.GetHighStrengthLowConfidenceAsync(0, 0.9, 10)));

        var dog = memory.Repository.AllEdges().First(e => e.Type == "IS" && e.FromNodeId.StartsWith("dog#")).FromNodeId;
        Assert.Equal(await memory.Repository.GetTypicalsOfAsync(dog), await sqlite.Repository.GetTypicalsOfAsync(dog));
        Assert.Equal((await memory.Ask("Does Pingu have a hat?")).Verdict, (await sqlite.Ask("Does Pingu have a hat?")).Verdict);
    }

    [Fact]
    public async Task Sqlite_RemembersAcrossRestartsWithoutMixingUpIndividuals()
    {
        var first = new TestGraph(store: OnFile(), run: "one");
        await first.Say("Penguins eat fish. Pingu is a penguin. A dog barked.");
        var oldDog = Assert.Single(first.Repository.AllEdges(), e => e.Type == "IS" && e.FromNodeId.StartsWith("dog#")).FromNodeId;
        Assert.Contains("~one", oldDog);
        ((IDisposable)first.Repository).Dispose();

        // A new process on the same file: what was read is still known
        var second = new TestGraph(store: OnFile(), run: "two");
        Assert.Equal(Verdicts.Yes, (await second.Ask("Does Pingu eat fish?")).Verdict);

        // The same conversation id in a new run meets a new dog, not the old one
        await second.Say("A dog barked.");
        var dogs = second.Repository.AllEdges().Where(e => e.Type == "IS" && e.FromNodeId.StartsWith("dog#")).Select(e => e.FromNodeId).Distinct().ToList();
        Assert.Equal(2, dogs.Count);
        Assert.Contains(oldDog, dogs);
    }

    [Fact]
    public async Task Sqlite_RevisesReweighsDeletesAndClears()
    {
        var g = new TestGraph(store: OnFile());
        await g.Say("Penguins eat fish.", sourceId: "alice", reliability: 0.6);
        var edge = await g.RequiredEdge("penguin", "EAT", "fish");

        var reviewer = new EdgeSource { SourceId = "reviewer:ana", Reliability = 0.95, Timestamp = g.Clock.UtcNow };
        var revised = await g.Repository.ReviseAsync(edge.Id, edge.Sources.Append(reviewer).ToList(), new Dictionary<string, string> { ["review"] = "confirmed" });
        Assert.True(revised!.Confidence > edge.Confidence);

        Assert.True(await g.Repository.SetSourceReliabilityAsync("alice", 0.2) >= 1);
        var reweighed = await g.Repository.GetEdgeByIdAsync(edge.Id);
        Assert.Equal(0.2, reweighed!.Sources.Single(s => s.SourceId == "alice").Reliability);
        Assert.Equal("confirmed", reweighed.Metadata["review"]);
        Assert.Equal(0, await g.Repository.SetSourceReliabilityAsync("nobody", 0.5));

        Assert.True(await g.Repository.DeleteEdgeAsync(edge.Id));
        Assert.Null(await g.Repository.GetEdgeByIdAsync(edge.Id));
        Assert.False(await g.Repository.DeleteEdgeAsync(edge.Id));
        Assert.Null(await g.Repository.ReviseAsync(edge.Id, edge.Sources, edge.Metadata));

        g.Repository.Clear();
        Assert.Empty(g.Repository.AllEdges());
        Assert.Null(await g.Repository.GetNodeAsync("penguin"));
    }

    [Fact]
    public void Sqlite_RefusesAGraphFromANewerVersion()
    {
        Directory.CreateDirectory(_folder);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = GraphFile, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }

        var engine = new ReinforcementEngine(new ReinforcementConfig(), new ManualClock(TestGraph.Start));
        var error = Assert.Throws<InvalidOperationException>(() => new SqliteSemanticEdgeRepository(engine, GraphFile));
        Assert.Contains("newer PrimeForge", error.Message);
    }

    [Fact]
    public void DiscourseIds_CarryTheRunsMark()
    {
        Assert.Equal("chat-7", new DiscourseStore().GetOrCreate("chat-7").DiscourseId);
        var marked = new DiscourseStore("k3f9a");
        Assert.Equal("chat-7~k3f9a", marked.GetOrCreate("chat-7").DiscourseId);
        Assert.Equal("dog#chat-7~k3f9a.1", marked.GetOrCreate("chat-7").NextReferentId("dog"));
        Assert.Matches("^[0-9a-f]{6}$", DiscourseStore.NewRun());
    }

    private static IEnumerable<string> Summary(IEnumerable<SemanticEdge> edges) => edges.Select(e =>
        $"{e.Id} c={e.Confidence:R} n={e.ReinforcementCount} h={e.AccessHistory.Count} at={e.LastAccessedAt:O} " +
        $"s={string.Join(",", e.Sources.Select(s => $"{s.SourceId}:{s.Reliability:R}"))} " +
        $"m={string.Join(",", e.Metadata.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => $"{m.Key}={m.Value}"))}");

    private static IEnumerable<string> Facts(IEnumerable<EdgeFact> facts) =>
        facts.Select(f => $"{f.Edge.Id} out={f.Outgoing} a={f.Activation:R} p={f.RetrievalProbability:R}");
}

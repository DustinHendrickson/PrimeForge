using Xunit;

namespace PrimeForge.Tests.Unit;

[Trait("Category", "Unit")]
public class SpreadingActivationTests
{
    private static async Task<TestGraph> BuildGraph()
    {
        var graph = new TestGraph();
        for (var i = 0; i < 3; i++) await graph.Say("Sundance is a dog.");
        await graph.Say("Sundance has a collar.");
        await graph.Say("Dogs have legs.");
        await graph.Say("Felix is a cat.");
        await graph.Say("Dustin has brown hair.");
        return graph;
    }

    [Fact]
    public async Task FromSundance_RanksDogAboveEverythingElse_AndReachesNoUnrelatedNodes()
    {
        var graph = await BuildGraph();

        var activated = await graph.Activation.ActivateAsync(new[] { "sundance" }, maxDepth: 3, threshold: 0.001);
        var ids = activated.Select(a => a.NodeId).ToList();
        var collar = ids.First(id => id.StartsWith("collar#"));

        Assert.Equal("dog", ids[0]);
        Assert.True(ids.IndexOf("dog") < ids.IndexOf(collar));
        Assert.DoesNotContain("cat", ids);
        Assert.DoesNotContain("felix", ids);
        Assert.DoesNotContain("dustin", ids);
        Assert.DoesNotContain("sundance", ids);

        var dog = activated[0];
        Assert.Equal(dog.Contributions.Sum(c => c.Amount), dog.Activation, 12);
        Assert.Contains(dog.Contributions, c => c.EdgeId == "sundance|IS|dog" && c.Depth == 1);
    }

    [Fact]
    public async Task EdgeTypeFilter_RestrictsWhichEdgesCarryActivation()
    {
        var graph = await BuildGraph();

        var activated = await graph.Activation.ActivateAsync(new[] { "sundance" }, 3, 0.001, new[] { "IS", "HAS" });
        var ids = activated.Select(a => a.NodeId).ToList();

        Assert.Equal("dog", ids[0]);
        Assert.Contains(ids, id => id.StartsWith("collar#"));
        Assert.Contains("leg", ids);
        Assert.DoesNotContain(ids, id => id.StartsWith("story:"));
    }

    [Fact]
    public async Task DecayedEdges_PassLessActivation()
    {
        var graph = await BuildGraph();
        var before = (await graph.Activation.ActivateAsync(new[] { "sundance" }, 1, 0.0)).Single(a => a.NodeId == "dog");

        graph.Clock.Advance(TimeSpan.FromDays(30));
        var after = (await graph.Activation.ActivateAsync(new[] { "sundance" }, 1, 0.0)).Single(a => a.NodeId == "dog");

        Assert.True(after.Activation < before.Activation);
    }

    [Fact]
    public async Task Activation_IsDeterministic()
    {
        var graph = await BuildGraph();

        var first = await graph.Activation.ActivateAsync(new[] { "sundance", "dustin" }, 3, 0.001);
        var second = await graph.Activation.ActivateAsync(new[] { "dustin", "sundance" }, 3, 0.001);

        Assert.Equal(first.Select(a => (a.NodeId, a.Activation)), second.Select(a => (a.NodeId, a.Activation)));
    }
}

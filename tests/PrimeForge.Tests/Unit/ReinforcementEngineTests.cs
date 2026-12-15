using Xunit;

namespace PrimeForge.Tests.Unit;

[Trait("Category", "Unit")]
public class ReinforcementEngineTests
{
    private static EdgeSource Source(string id, double? reliability = null) =>
        new() { SourceId = id, RawText = "Sundance is a dog", Timestamp = TestGraph.Start, Reliability = reliability };

    [Fact]
    public void RepeatedAssertions_FromSameSource_RaiseStrength_ButNotConfidence()
    {
        var graph = new TestGraph();
        var edge = new SemanticEdge { Id = "sundance|IS|dog" };

        graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("alice"));
        var strengthAfterOne = graph.Engine.GetStrength(edge).Activation;
        var confidenceAfterOne = edge.Confidence;

        for (var i = 0; i < 9; i++) graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("alice"));

        Assert.True(graph.Engine.GetStrength(edge).Activation > strengthAfterOne);
        Assert.Equal(confidenceAfterOne, edge.Confidence, 12);
        Assert.Equal(10, edge.ReinforcementCount);
        Assert.Equal(10, edge.Sources.Count); // every restatement is still recorded as provenance
    }

    [Fact]
    public void Confidence_RisesOnlyWithIndependentSources_AsNoisyOr()
    {
        var graph = new TestGraph();
        var edge = new SemanticEdge { Id = "sundance|IS|dog" };

        graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("alice", 0.6));
        Assert.Equal(0.6, edge.Confidence, 12);

        graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("bob", 0.5));
        Assert.Equal(1 - 0.4 * 0.5, edge.Confidence, 12);

        // A more reliable restatement from an existing source counts once, at its best reliability
        graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("bob", 0.9));
        Assert.Equal(1 - 0.4 * 0.1, edge.Confidence, 12);
    }

    [Fact]
    public void CoOccurrenceAndSuccessfulUse_NeverChangeConfidence()
    {
        var graph = new TestGraph();
        var edge = new SemanticEdge { Id = "sundance|IS|dog" };
        graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("alice"));
        var confidence = edge.Confidence;
        var strength = graph.Engine.GetStrength(edge).Activation;

        for (var i = 0; i < 20; i++)
        {
            graph.Engine.Reinforce(edge, ReinforcementSignal.CoOccurrence, Source("alice"));
            graph.Engine.Reinforce(edge, ReinforcementSignal.SuccessfulUse, Source("query"));
        }

        Assert.Equal(confidence, edge.Confidence, 12);
        Assert.Single(edge.Sources);
        Assert.True(graph.Engine.GetStrength(edge).Activation > strength);
    }

    [Fact]
    public void SignalWeights_AreTakenFromConfig()
    {
        var graph = new TestGraph();
        var edge = new SemanticEdge { Id = "x" };

        var assertion = graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("a"));
        var coOccurrence = graph.Engine.Reinforce(edge, ReinforcementSignal.CoOccurrence);
        var use = graph.Engine.Reinforce(edge, ReinforcementSignal.SuccessfulUse);

        Assert.Equal(graph.Config.AssertionWeight, assertion.Weight);
        Assert.Equal(graph.Config.CoOccurrenceWeight, coOccurrence.Weight);
        Assert.Equal(graph.Config.SuccessfulUseWeight, use.Weight);
    }

    [Fact]
    public void Decay_LowersActivation_OverSimulatedTime_PerActR()
    {
        var graph = new TestGraph();
        var edge = new SemanticEdge { Id = "sundance|IS|dog" };
        graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("alice"));

        var fresh = graph.Engine.GetStrength(edge);
        graph.Clock.Advance(TimeSpan.FromHours(10));
        var tenHours = graph.Engine.GetStrength(edge);
        graph.Clock.Advance(TimeSpan.FromHours(90));
        var hundredHours = graph.Engine.GetStrength(edge);

        Assert.True(fresh.Activation > tenHours.Activation);
        Assert.True(tenHours.Activation > hundredHours.Activation);
        Assert.True(fresh.RetrievalProbability > hundredHours.RetrievalProbability);

        // A = ln(1 * 100^-0.5) = -ln(10)
        Assert.Equal(-Math.Log(10), hundredHours.Activation, 9);
        // Lazy: reading strength did not mutate the edge
        Assert.Equal(1, edge.ReinforcementCount);
    }

    [Fact]
    public void Strength_IsFullyExplainedByItsContributions()
    {
        var graph = new TestGraph();
        var edge = new SemanticEdge { Id = "x" };
        graph.Engine.Reinforce(edge, ReinforcementSignal.Assertion, Source("alice"));
        graph.Clock.Advance(TimeSpan.FromHours(4));
        graph.Engine.Reinforce(edge, ReinforcementSignal.SuccessfulUse, Source("query"));
        graph.Clock.Advance(TimeSpan.FromHours(5));

        var strength = graph.Engine.GetStrength(edge);

        Assert.Equal(2, strength.Contributions.Count);
        Assert.Equal(1.0 * Math.Pow(9, -0.5), strength.Contributions[0].Value, 12);
        Assert.Equal(0.5 * Math.Pow(5, -0.5), strength.Contributions[1].Value, 12);
        Assert.Equal(Math.Log(strength.Contributions.Sum(c => c.Value)), strength.Activation, 12);
        Assert.Equal("query", strength.Contributions[1].SourceId);
    }

    [Fact]
    public void CappedHistory_ApproximatesFullHistory()
    {
        var full = new TestGraph(new ReinforcementConfig { MaxAccessHistory = 1000 });
        var capped = new TestGraph(new ReinforcementConfig { MaxAccessHistory = 5 });
        var fullEdge = new SemanticEdge { Id = "x" };
        var cappedEdge = new SemanticEdge { Id = "x" };

        for (var i = 0; i < 60; i++)
        {
            full.Engine.Reinforce(fullEdge, ReinforcementSignal.Assertion, Source("a"));
            capped.Engine.Reinforce(cappedEdge, ReinforcementSignal.Assertion, Source("a"));
            full.Clock.Advance(TimeSpan.FromHours(2));
            capped.Clock.Advance(TimeSpan.FromHours(2));
        }

        Assert.Equal(5, cappedEdge.AccessHistory.Count);
        Assert.Equal(55, cappedEdge.EvictedAccessCount);
        Assert.Equal(60, cappedEdge.ReinforcementCount);
        Assert.Equal(full.Engine.GetStrength(fullEdge).Activation, capped.Engine.GetStrength(cappedEdge).Activation, 1);
    }

    [Fact]
    public void Generalize_RecordsOriginAndScaledWeight_WithoutTouchingConfidence()
    {
        var graph = new TestGraph();
        var instance = new SemanticEdge { Id = "sundance|HAS|legs", Scope = EdgeScope.Instance };
        var typical = new SemanticEdge { Id = "dog|HAS|legs", Scope = EdgeScope.Typical };

        var origin = graph.Engine.Reinforce(instance, ReinforcementSignal.Assertion, Source("alice"));
        var generalized = graph.Engine.Generalize(typical, instance, origin);

        Assert.Equal(origin.Weight * graph.Config.GeneralizationRate, generalized.Weight, 12);
        Assert.Equal(ReinforcementSignal.Generalization, generalized.Signal);
        Assert.Equal(instance.Id, generalized.OriginEdgeId);
        Assert.Equal(0.0, typical.Confidence);
        Assert.Empty(typical.Sources);
    }
}

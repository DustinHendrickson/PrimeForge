using Xunit;

namespace PrimeForge.Tests.Unit;

[Trait("Category", "Unit")]
public class SemanticGraphServiceTests
{
    [Fact]
    public async Task RestatingAFact_ReinforcesTheExistingEdge_InsteadOfDuplicating()
    {
        var graph = new TestGraph();

        await graph.Say("Sundance is a dog.");
        var first = await graph.RequiredEdge("Sundance", "IS", "dog");
        var firstStrength = graph.Engine.GetStrength(first).Activation;

        await graph.Say("Sundance is a dog.");
        await graph.Say("Sundance is a dog.");
        var isEdges = graph.Repository.AllEdges().Where(e => e.FromNodeId == "sundance" && e.Type == "IS").ToList();

        var edge = Assert.Single(isEdges);
        Assert.Equal(3, edge.ReinforcementCount);
        Assert.True(graph.Engine.GetStrength(edge).Activation > firstStrength);
        Assert.Equal(EdgeScope.Instance, edge.Scope);
    }

    [Fact]
    public async Task RepeatedAssertions_RaiseStrength_ConfidenceOnlyRisesWithNewSources()
    {
        var graph = new TestGraph();

        await graph.Say("Sundance is a dog.", sourceId: "alice");
        var once = await graph.RequiredEdge("Sundance", "IS", "dog");

        for (var i = 0; i < 5; i++) await graph.Say("Sundance is a dog.", sourceId: "alice");
        var repeated = await graph.RequiredEdge("Sundance", "IS", "dog");

        Assert.True(graph.Engine.GetStrength(repeated).Activation > graph.Engine.GetStrength(once).Activation);
        Assert.Equal(once.Confidence, repeated.Confidence, 12);

        await graph.Say("Sundance is a dog.", sourceId: "bob");
        var corroborated = await graph.RequiredEdge("Sundance", "IS", "dog");

        Assert.True(corroborated.Confidence > repeated.Confidence);
        Assert.Equal(2, corroborated.Sources.Select(s => s.SourceId).Distinct().Count());
        Assert.All(corroborated.Sources, s => Assert.Equal("is_noun_complement", s.Provenance!.ScriptId));
    }

    [Fact]
    public async Task InstanceReinforcement_PartlyLiftsTheTypicalEdge()
    {
        var graph = new TestGraph();
        await graph.Say("Sundance is a dog.");

        await graph.Say("Sundance has legs.");

        var instance = await graph.RequiredEdge("Sundance", "HAS", "leg");
        var typical = await graph.RequiredEdge("dog", "HAS", "leg");
        var instanceStrength = graph.Engine.GetStrength(instance);
        var typicalStrength = graph.Engine.GetStrength(typical);

        Assert.Equal(EdgeScope.Instance, instance.Scope);
        Assert.Equal(EdgeScope.Typical, typical.Scope);
        Assert.Equal("leg", typical.ToNodeId); // Sundance's legs (a referent) generalize to the kind "leg"
        Assert.True(typicalStrength.Activation < instanceStrength.Activation);
        Assert.Equal(
            graph.Config.GeneralizationRate * instanceStrength.Contributions.Sum(c => c.Value),
            typicalStrength.Contributions.Sum(c => c.Value), 12);

        var access = Assert.Single(typical.AccessHistory);
        Assert.Equal(ReinforcementSignal.Generalization, access.Signal);
        Assert.Equal(instance.Id, access.OriginEdgeId);
        Assert.Equal(0.0, typical.Confidence);
    }

    [Fact]
    public async Task IsEdges_AreNotGeneralized()
    {
        var graph = new TestGraph();
        await graph.Say("Sundance is a dog.");
        await graph.Say("Sundance is a dog.");

        Assert.Null(await graph.Edge("dog", "IS", "dog"));
    }

    [Fact]
    public async Task MentioningLinkedConceptsTogether_RecordsCoOccurrence()
    {
        var graph = new TestGraph();
        await graph.Say("Sundance is a dog.");

        // Mentions Sundance and dog together without restating IS
        var read = await graph.Say("Sundance likes the dog.");

        Assert.Contains("sundance|IS|dog", read.CoOccurredEdgeIds);
        var edge = await graph.RequiredEdge("Sundance", "IS", "dog");
        Assert.Equal(ReinforcementSignal.CoOccurrence, edge.AccessHistory.Last().Signal);
        Assert.Single(edge.Sources); // association, not evidence
    }

    [Fact]
    public async Task StoryInstance_LinksParticipantsByRole()
    {
        var graph = new TestGraph();
        var read = await graph.Say("Dustin gave Felix a ball in the park yesterday.");

        var story = read.Sentences[0].Result.Story;
        Assert.Equal("give", story.Event);
        Assert.Equal(new[] { "dustin" }, story.Roles["ACTOR"]);
        Assert.Equal(new[] { "felix" }, story.Roles["RECIPIENT"]);
        Assert.StartsWith("ball#", story.Roles["OBJECT"].Single());
        Assert.StartsWith("park#", story.Roles["LOCATION"].Single());
        Assert.Equal("yesterday", story.Time!.Value);
        Assert.NotNull(await graph.Edge("story:give", "ACTOR", "Dustin"));
    }

    [Fact]
    public async Task SuccessfulUse_ReinforcesExistingEdge_AndIgnoresMissingOnes()
    {
        var graph = new TestGraph();
        await graph.Say("Sundance is a dog.");

        var used = await graph.Service.ReinforceExistingAsync("sundance", "IS", "dog", ReinforcementSignal.SuccessfulUse);
        var missing = await graph.Service.ReinforceExistingAsync("sundance", "IS", "cat", ReinforcementSignal.SuccessfulUse);

        Assert.NotNull(used);
        Assert.Equal(ReinforcementSignal.SuccessfulUse, used!.Edge.AccessHistory.Last().Signal);
        Assert.Null(missing);
        Assert.Null(await graph.Edge("Sundance", "IS", "cat"));
    }

    [Fact]
    public async Task HighStrengthLowConfidence_FlagsRepeatedPoorlySourcedClaims()
    {
        var graph = new TestGraph();
        for (var i = 0; i < 10; i++) await graph.Say("Sundance is a cat.", sourceId: "rumor", reliability: 0.1);
        await graph.Say("Sundance is a dog.", sourceId: "vet", reliability: 0.95);

        var suspect = await graph.Repository.GetHighStrengthLowConfidenceAsync(0.7, 0.5, 10);

        var fact = Assert.Single(suspect);
        Assert.Equal("sundance|IS|cat", fact.Edge.Id);
    }

    [Fact]
    public async Task LlmRepetition_DoesNotOutweighOneUserStatement()
    {
        var graph = new TestGraph();
        await graph.Say("Sundance is a dog.", sourceId: "user-1", role: "user");
        for (var i = 0; i < 5; i++) await graph.Say("Sundance is a wolf.", sourceId: "llm", role: "llm");

        var userFact = await graph.RequiredEdge("Sundance", "IS", "dog");
        var llmFact = await graph.RequiredEdge("Sundance", "IS", "wolf");

        Assert.True(userFact.Confidence > llmFact.Confidence);
        Assert.Equal(graph.Config.LlmReliability, llmFact.Confidence, 12);
        Assert.True(graph.Engine.GetStrength(llmFact).Activation > graph.Engine.GetStrength(userFact).Activation);
    }

    [Fact]
    public async Task NegatedAndReportedFacts_AreStoredSeparatelyFromPlainFacts()
    {
        var graph = new TestGraph();
        await graph.Say("Sundance is not a cat.");
        await graph.Say("Dustin thinks Sundance is a wolf.");

        Assert.Null(await graph.Edge("Sundance", "IS", "cat"));
        Assert.NotNull(await graph.Edge("Sundance", "NOT(IS)", "cat"));
        Assert.Null(await graph.Edge("Sundance", "IS", "wolf"));
        Assert.NotNull(await graph.Edge("Sundance", "THINK(IS)", "wolf"));
    }
}

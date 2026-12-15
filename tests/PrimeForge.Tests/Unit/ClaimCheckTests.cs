using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>
/// Statements checked against the graph: the same goals, evidence and inference as the yes/no question about them,
/// reported per fact and per sentence, with nothing written.
/// </summary>
[Trait("Category", "Unit")]
public class ClaimCheckTests
{
    private static async Task<SentenceCheck> Check(TestGraph graph, string statement, string verdict)
    {
        var result = await graph.Answerer.CheckAsync(new CheckRequest { Text = statement, ConversationId = "t" });
        var check = Assert.Single(result.Sentences);
        if (check.Verdict != verdict)
            throw new Xunit.Sdk.XunitException($"{statement} → expected {verdict}\n  got {check.Verdict}: {check.Text}\n  claims: "
                + string.Join(" | ", check.Claims.Select(c => $"{c.Claim} → {c.Verdict}")));
        return check;
    }

    [Fact]
    public async Task Statements_AreSupported_Contradicted_OrNew()
    {
        var g = new TestGraph();
        await g.Say("Dustin has a dog named Rex. Dogs are animals. Dustin does not have a car. Penguins are birds. Birds can fly. "
                    + "Penguins cannot fly. Pingu is a penguin.");

        var animal = await Check(g, "Rex is an animal.", ClaimVerdicts.Supported);
        Assert.Contains(animal.Evidence, e => e.Line == "KIND: {dog, animal}");

        var car = await Check(g, "Dustin has a car.", ClaimVerdicts.Contradicted);
        Assert.Equal("Contradicted: NOT(HAS): {Dustin, car}", car.Text);

        await Check(g, "Pingu can fly.", ClaimVerdicts.Contradicted);
        await Check(g, "Pingu cannot fly.", ClaimVerdicts.Supported);

        var cat = await Check(g, "Rex is a cat.", ClaimVerdicts.New);
        Assert.Equal("New: IS: {Rex, cat}", cat.Text);
        Assert.Equal(0, cat.Confidence);
    }

    [Fact]
    public async Task ASentence_IsContradictedByAnyOfItsFacts_AndNewForWhatItAdds()
    {
        var g = new TestGraph();
        await g.Say("Dustin has brown hair. Rex is a dog.");

        var black = await Check(g, "Dustin has black hair.", ClaimVerdicts.Contradicted);
        Assert.Contains(black.Claims, c => c.Claim == "HAS: {Dustin, ?hair}" && c.Verdict == ClaimVerdicts.Supported);
        Assert.Contains(black.Claims, c => c.Claim == "DESCRIPTOR: {?hair, black}" && c.Verdict == ClaimVerdicts.Contradicted);

        var barked = await Check(g, "Rex is a dog and Rex barked.", ClaimVerdicts.New);
        Assert.Equal("New: EVENT: {bark, ACTOR Rex}", barked.Text);

        // Questions assert nothing; a greeting has nothing to check
        Assert.Empty((await g.Answerer.CheckAsync(new CheckRequest { Text = "Is Rex a dog?", ConversationId = "t" })).Sentences);
        await Check(g, "Hello.", ClaimVerdicts.Empty);
    }

    [Fact]
    public async Task ValuesOnOneScale_ExcludeEachOther()
    {
        var g = new TestGraph();
        await g.Say("Dustin has brown hair. Elephants are gray. Dumbo is an elephant. The flag is red. The flag is white.");

        var black = await Check(g, "Dustin has black hair.", ClaimVerdicts.Contradicted);
        Assert.Contains(black.Evidence, e => e.Line == "DESCRIPTOR: {hair, brown}" && e.Rule == "other-value" && e.Polarity == "negative");
        await Check(g, "Dustin's hair is not black.", ClaimVerdicts.Supported);
        // Inherited values exclude too; a different scale says nothing
        await Check(g, "Dumbo is pink.", ClaimVerdicts.Contradicted);
        await Check(g, "Dumbo is old.", ClaimVerdicts.New);

        // The question reads the same way, and a value stated outright still wins over the others
        var hair = await g.Ask("Is Dustin's hair black?");
        Assert.Equal(Verdicts.No, hair.Verdict);
        Assert.Equal(Verdicts.Yes, (await g.Ask("Is the flag white?")).Verdict);
        Assert.Equal(Verdicts.No, (await g.Ask("Is the flag blue?")).Verdict);
    }

    [Fact]
    public async Task AKindsNumber_BelongsToTheSentenceThatGaveIt()
    {
        var g = new TestGraph();
        await g.Say("Dogs have four legs. Spiders have eight legs. Rex is a dog.");

        await Check(g, "Dogs have four legs.", ClaimVerdicts.Supported);
        await Check(g, "Spiders have eight legs.", ClaimVerdicts.Supported);
        // Both number the kind leg: the spiders' eight is no evidence about dogs, and dogs' four rules it out
        var eight = await Check(g, "Dogs have eight legs.", ClaimVerdicts.Contradicted);
        Assert.Contains(eight.Evidence, e => e.Line == "QUANTITY: {leg, four}" && e.Rule == "other-value");
        await Check(g, "Rex has three legs.", ClaimVerdicts.Contradicted);

        Assert.Equal(Verdicts.No, (await g.Ask("Do dogs have eight legs?")).Verdict);
        Assert.Equal(Verdicts.Yes, (await g.Ask("Do spiders have eight legs?")).Verdict);
    }

    [Fact]
    public async Task Checking_WritesNothing_AndLeavesTheConversationAsItWas()
    {
        var g = new TestGraph();
        await g.Say("Dustin has a dog named Rex.");
        var edges = g.Repository.AllEdges().Select(e => (e.Id, e.Confidence, e.ReinforcementCount)).ToList();
        var sentences = g.Discourses.Find("t")!.SentenceCount;

        await g.Answerer.CheckAsync(new CheckRequest { Text = "Rex is a cat. It has a ball.", ConversationId = "t" });

        Assert.Equal(edges, g.Repository.AllEdges().Select(e => (e.Id, e.Confidence, e.ReinforcementCount)).ToList());
        Assert.Equal(sentences, g.Discourses.Find("t")!.SentenceCount);
    }

    [Fact]
    public async Task WhatANounPhraseReferTo_IsTakenForGranted_NotDenied()
    {
        var g = new TestGraph();
        await g.Say("Dustin has a dog named Rex. Dustin's hair is not black. The big dog is not brown.");

        // "Dustin's hair is not black" denies the color, not the hair
        Assert.Equal(Verdicts.Yes, (await g.Ask("Does Dustin have hair?")).Verdict);
        Assert.Equal(Verdicts.No, (await g.Ask("Is Dustin's hair black?")).Verdict);
        Assert.Null(await g.Edge("dog", "NOT(DESCRIPTOR)", "big"));
        Assert.NotNull(await g.Edge("dog", "NOT(DESCRIPTOR)", "brown"));
    }
}

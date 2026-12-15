using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>The sidecar loop: the user's turn read before the model, the model's reply checked before it is remembered.</summary>
[Trait("Category", "Unit")]
public class SidecarTests
{
    private static Task<TurnResult> User(TestGraph g, string text) =>
        g.Sidecar.ReadUserTurnAsync(new TurnRequest { ConversationId = "chat", SourceId = "dustin", Text = text });

    private static Task<TurnResult> Model(TestGraph g, string text, bool writeContradicted = false) =>
        g.Sidecar.ReadModelTurnAsync(new TurnRequest { ConversationId = "chat", Text = text, WriteContradicted = writeContradicted });

    [Fact]
    public async Task UserTurn_RemembersStatements_AnswersQuestionsInOrder_AndGroundsOnWhatWasKnown()
    {
        var g = new TestGraph();
        var first = await User(g, "I have a dog named Rex. Rex is brown.");
        Assert.All(first.Sentences, s => Assert.Equal(TurnActions.Remembered, s.Action));
        // "I" is the user, by name
        Assert.NotNull(await g.Edge("dustin", "HAS", "Rex"));
        // Nothing was known before the message, and the model has the message itself
        Assert.Equal(string.Empty, first.Grounding);

        var second = await User(g, "Rex likes balls. Does Rex like balls? Is Rex brown? Is Rex a cat?");
        Assert.Equal(new[] { TurnActions.Remembered, TurnActions.Answered, TurnActions.Answered, TurnActions.Answered },
            second.Sentences.Select(s => s.Action));
        // A question sees the statements before it in the same message
        Assert.Equal(Verdicts.Yes, second.Sentences[1].Answer!.Verdict);
        Assert.Equal(Verdicts.Unknown, second.Sentences[3].Answer!.Verdict);
        Assert.Equal(new { Questions = 3, Answered = 2 }, new { second.Summary.Questions, second.Summary.Answered });

        Assert.Contains("Answers from memory:\n- Does Rex like balls? → Yes", second.Grounding);
        Assert.Contains("- HAS: {dustin, Rex} (0.70; dustin)", second.Grounding);
        // What this message itself said is not repeated back
        Assert.DoesNotContain("\n- FEEL(GOOD): {Rex, ball}", second.Grounding);
        Assert.DoesNotContain("lexicon", second.Grounding);
    }

    [Fact]
    public async Task UserTurn_RemembersAConflict_AndReportsIt()
    {
        var g = new TestGraph();
        await User(g, "Rex is a dog. Rex is brown.");
        var turn = await User(g, "Rex is white.");

        var white = Assert.Single(turn.Sentences);
        Assert.Equal((TurnActions.Remembered, ClaimVerdicts.Contradicted), (white.Action, white.Check!.Verdict));
        Assert.NotNull(await g.Edge("Rex", "DESCRIPTOR", "white"));
        Assert.Contains("Conflicts with memory", turn.Grounding);
        Assert.Contains("\"Rex is white.\" Contradicted: DESCRIPTOR: {Rex, brown}", turn.Grounding);
    }

    [Fact]
    public async Task ModelTurn_HoldsBackContradictions_EchoesWhatIsKnown_AndRemembersTheRestAtLowReliability()
    {
        var g = new TestGraph();
        await User(g, "I have a dog named Rex. Rex is brown. Dogs have four legs.");
        var isDog = await g.RequiredEdge("Rex", "IS", "dog");
        var (confidence, uses) = (isDog.Confidence, isDog.AccessHistory.Count(a => a.Signal == ReinforcementSignal.SuccessfulUse));

        var reply = await Model(g, "Rex is a brown dog. Rex has three legs. Rex likes bones.");

        Assert.Equal(new[] { TurnActions.Echoed, TurnActions.HeldBack, TurnActions.Remembered }, reply.Sentences.Select(s => s.Action));
        Assert.Equal(new { Contradicted = 1, HeldBack = 1, Remembered = 1 },
            new { reply.Summary.Contradicted, reply.Summary.HeldBack, reply.Summary.Remembered });

        // The hallucination never reaches memory
        Assert.Null(await g.Edge("leg", "QUANTITY", "three"));
        Assert.Contains("\"Rex has three legs.\" Contradicted: QUANTITY: {leg, four} (0.70) [held back]", reply.Grounding);

        // An echo is used, not believed again
        isDog = await g.RequiredEdge("Rex", "IS", "dog");
        Assert.Equal(confidence, isDog.Confidence, 9);
        Assert.Equal(uses + 1, isDog.AccessHistory.Count(a => a.Signal == ReinforcementSignal.SuccessfulUse));
        Assert.DoesNotContain(isDog.Sources, s => s.SourceId == "assistant");

        // Something new is kept, as the model's
        var bones = await g.RequiredEdge("Rex", "FEEL(GOOD)", "bone");
        Assert.Equal(g.Config.LlmReliability, bones.Confidence, 6);
        Assert.Equal("assistant", Assert.Single(bones.Sources).SourceId);
    }

    [Fact]
    public async Task ModelTurn_YouIsTheUser()
    {
        var g = new TestGraph();
        await User(g, "My hair is black.");

        var reply = await Model(g, "Your hair is brown.");

        Assert.Equal(TurnActions.HeldBack, Assert.Single(reply.Sentences).Action);
        Assert.Contains("DESCRIPTOR: {hair, black}", reply.Grounding);
    }

    [Fact]
    public async Task ModelTurn_CanRememberContradictionsWhenAsked()
    {
        var g = new TestGraph();
        await User(g, "Rex is a dog. Rex is brown.");

        var reply = await Model(g, "Rex is white.", writeContradicted: true);

        Assert.Equal(TurnActions.Remembered, Assert.Single(reply.Sentences).Action);
        Assert.Contains("[remembered anyway]", reply.Grounding);
        Assert.Equal(g.Config.LlmReliability, (await g.RequiredEdge("Rex", "DESCRIPTOR", "white")).Confidence, 6);
    }

    [Fact]
    public async Task ATurn_NeedsAConversation()
    {
        var g = new TestGraph();
        await Assert.ThrowsAsync<ArgumentException>(() => g.Sidecar.ReadUserTurnAsync(new TurnRequest { Text = "Rex is a dog." }));
    }
}

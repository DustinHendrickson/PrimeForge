using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>Who knows, believes or said what. A fact being so never shows that anyone knows it.</summary>
public class AttitudeQuestionTests
{
    private static async Task<TestGraph> Told(params string[] sentences)
    {
        var graph = new TestGraph();
        foreach (var sentence in sentences) await graph.Say(sentence);
        return graph;
    }

    [Theory]
    [InlineData("Does Dustin believe that John is wealthy?", Verdicts.Yes)]
    [InlineData("Does Maria believe that John is wealthy?", Verdicts.Unknown)]   // someone else does
    [InlineData("Does Dustin believe that Max is wealthy?", Verdicts.Unknown)]
    [InlineData("Is John wealthy?", Verdicts.Unknown)]                           // a belief is not a fact
    [InlineData("Does Dustin know that John owns a truck?", Verdicts.Unknown)]   // a fact is not knowledge of it
    [InlineData("Does Anna know that Max owns a car?", Verdicts.Yes)]
    [InlineData("Does Anna believe that Max has a car?", Verdicts.Yes)]          // knowing is also thinking so
    [InlineData("Does Max own a car?", Verdicts.Yes)]                            // what is known is so
    [InlineData("Does Anna know that Max owns a blue car?", Verdicts.Unknown)]
    [InlineData("Does Maria know that Rex is a dog?", Verdicts.No)]
    [InlineData("Is Rex a dog?", Verdicts.Yes)]                                  // not knowing it does not make it false
    [InlineData("Does Felix believe that John is wealthy?", Verdicts.No)]        // believes otherwise
    [InlineData("Does Anna think that Dustin believes that John is poor?", Verdicts.Yes)]
    [InlineData("Does Dustin believe that John is poor?", Verdicts.Unknown)]     // only Anna thinks he does
    [InlineData("Did Dustin tell Maria that John is tired?", Verdicts.Yes)]
    [InlineData("Did Dustin tell Anna that John is tired?", Verdicts.Unknown)]
    [InlineData("Does Maria know that John is tired?", Verdicts.Unknown)]        // being told is not knowing
    public async Task TheHolderDecides(string question, string verdict)
    {
        var graph = await Told("Dustin believes that John is wealthy.", "Anna knows that Max owns a red car.", "John owns a truck.",
            "Maria does not know that Rex is a dog.", "Felix believes that John is not wealthy.",
            "Anna thinks that Dustin believes that John is poor.", "Dustin told Maria that John is tired.");
        var answer = await graph.Ask(question);
        Assert.True(answer.Verdict == verdict, $"{question} → expected {verdict}, got {answer.Verdict}: {answer.Text}");
    }

    [Fact]
    public async Task Who_NamesTheHolder()
    {
        var graph = await Told("Anna knows that Max owns a red car.", "Dustin believes that John is wealthy.");
        Assert.Equal("Anna", (await graph.Ask("Who knows that Max owns a car?")).Text);
        Assert.Equal("Dustin", (await graph.Ask("Who believes that John is wealthy?")).Text);
        Assert.Equal(Verdicts.Unknown, (await graph.Ask("Who knows that John is wealthy?")).Verdict);
    }

    [Fact]
    public async Task ABeliefHeldThen_IsNotABeliefHeldNow()
    {
        var graph = await Told("Felix believed that John was poor.");
        Assert.Equal(Verdicts.Yes, (await graph.Ask("Did Felix believe that John was poor?")).Verdict);
        Assert.Equal(Verdicts.Unknown, (await graph.Ask("Does Felix believe that John is poor?")).Verdict);
    }

    [Fact]
    public async Task TheAnswer_ReadsAsWhoHoldsWhat()
    {
        var graph = await Told("Dustin believes that John is wealthy.");
        Assert.Equal("Yes: Dustin think: John be wealthy", (await graph.Ask("Does Dustin believe that John is wealthy?")).Text);
    }

    /// <summary>A statement that someone knows P is checked on both counts: that they know it, and that it is so.</summary>
    [Fact]
    public async Task ClaimsAboutKnowledge_AreCheckedAgainstTheHolder()
    {
        var graph = await Told("John owns a truck.");
        var check = Assert.Single((await graph.Answerer.CheckAsync(new CheckRequest { Text = "Dustin knows that John owns a truck.", ConversationId = "t" })).Sentences);
        Assert.Equal(ClaimVerdicts.New, check.Verdict);
        Assert.Contains(check.Claims, c => c.Claim.StartsWith("KNOW") && c.Verdict == ClaimVerdicts.New);
        Assert.Contains(check.Claims, c => c.Claim.StartsWith("HAS") && c.Verdict == ClaimVerdicts.Supported);
    }
}

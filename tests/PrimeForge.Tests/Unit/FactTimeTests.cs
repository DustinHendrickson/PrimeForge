using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>Valid time: what was so, what is so, and which sentence changed it. Nothing is ever deleted to get there.</summary>
public class FactTimeTests
{
    private static async Task Expect(TestGraph graph, string question, string verdict)
    {
        var answer = await graph.Ask(question);
        Assert.True(answer.Verdict == verdict, $"{question} → expected {verdict}, got {answer.Verdict}: {answer.Text}");
    }

    private static async Task<TestGraph> Told(params string[] sentences)
    {
        var graph = new TestGraph();
        foreach (var sentence in sentences)
        {
            await graph.Say(sentence);
            graph.Clock.Advance(TimeSpan.FromHours(1));
        }
        return graph;
    }

    [Theory]
    [InlineData("Dustin had a car.", "Does Dustin have a car?", "Did Dustin have a car?")]
    [InlineData("Anna was happy.", "Is Anna happy?", "Was Anna happy?")]
    [InlineData("John used to own a truck.", "Does John own a truck?", "Did John own a truck?")]
    [InlineData("Rex will be big.", "Is Rex big?", "Will Rex be big?")]
    public async Task Tense_IsPartOfTheFact(string told, string now, string then)
    {
        var graph = await Told(told);
        await Expect(graph, now, Verdicts.Unknown);
        await Expect(graph, then, Verdicts.Yes);
        Assert.Contains((await graph.Ask(now)).Context, e => e.Polarity == "other-time");
    }

    [Fact]
    public async Task Selling_EndsHaving_AndKeepsTheHistory()
    {
        var graph = await Told("My brother John owns a red truck.", "John moved to Texas.", "John sold his truck.");
        await Expect(graph, "Does John own the truck?", Verdicts.No);
        await Expect(graph, "Did John own the truck?", Verdicts.Yes);
        Assert.Equal("John", (await graph.Ask("Who owned the truck?")).Text);
        Assert.Equal(Verdicts.Unknown, (await graph.Ask("Who owns the truck?")).Verdict);
        Assert.Equal("Texas", (await graph.Ask("Where did John move?")).Text);
        Assert.Equal("red", (await graph.Ask("What color is the truck?")).Text);

        // Selling one truck does not show he has no other
        await Expect(graph, "Does John own a truck?", Verdicts.Unknown);

        // The first assertion is still there, untouched
        var had = await graph.RequiredEdge("John", "HAS", "truck");
        Assert.Contains(had.Sources, s => s.RawText == "My brother John owns a red truck." && s.Provenance!.When == null);
        Assert.Contains(had.Sources, s => s.Provenance!.When?.Relation == FactTime.Until);
    }

    [Fact]
    public async Task AnAnswer_SaysWhichSentenceChangedIt_AndWhichScriptReadIt()
    {
        var graph = await Told("John owns a truck.", "John sold his truck yesterday.");
        var evidence = Assert.Single((await graph.Ask("Does John own the truck?")).Evidence);
        Assert.Equal("NOT(HAS): {John, truck}", evidence.Line);
        var why = Assert.Single(evidence.Assertions);
        Assert.Equal("John sold his truck yesterday.", why.Sentence);
        Assert.Equal("molecule:SELL", why.Script);
        Assert.Equal("alice", why.Source);
        Assert.Equal(TestGraph.Start.AddHours(1), why.RecordedAt);
        Assert.Equal("since yesterday (2025-12-31)", why.When);
    }

    [Fact]
    public async Task Possession_FollowsEachSale()
    {
        var graph = await Told("Dustin sold his car to Maria.");
        await Expect(graph, "Does Dustin own the car?", Verdicts.No);
        await Expect(graph, "Does Maria own the car?", Verdicts.Yes);
        await graph.Say("Maria sold the car to Dustin.");
        await Expect(graph, "Does Dustin own the car?", Verdicts.Yes);
        await Expect(graph, "Does Maria own the car?", Verdicts.No);
        await Expect(graph, "Did Maria own the car?", Verdicts.Yes);
    }

    [Fact]
    public async Task WithinOneText_LaterSentencesComeLater()
    {
        // One text is read in one instant: only the order of its sentences tells before from after
        var graph = await Told("Dustin bought a car. Dustin sold the car.");
        await Expect(graph, "Does Dustin own the car?", Verdicts.No);
        graph = await Told("John owns a car. John sold the car. John bought the car.");
        await Expect(graph, "Does John own the car?", Verdicts.Yes);
    }

    [Theory]
    [InlineData("John no longer owns the truck.")]
    [InlineData("John does not own the truck anymore.")]
    public async Task NoLonger_DeniesNow_AndAffirmsBefore(string sentence)
    {
        var graph = await Told(sentence);
        await Expect(graph, "Does John own the truck?", Verdicts.No);
        await Expect(graph, "Did John own the truck?", Verdicts.Yes);
    }

    [Fact]
    public async Task ADisagreement_IsNotAChange()
    {
        var graph = await Told("John owns the truck.", "John does not own the truck.");
        await Expect(graph, "Does John own the truck?", Verdicts.Conflicting);

        // Said to have it after he sold it: one of the two is wrong, or something went untold
        graph = await Told("John owns the truck.", "John sold the truck.", "John owns the truck.");
        await Expect(graph, "Does John own the truck?", Verdicts.Conflicting);
    }

    /// <summary>The phrase "John's truck" after the sale names the truck; it does not say he has it back.</summary>
    [Fact]
    public async Task ReferringToIt_DoesNotUndoTheChange()
    {
        var graph = await Told("John owns a truck.", "John sold the truck.", "John's truck was old.");
        await Expect(graph, "Does John own the truck?", Verdicts.No);
    }

    [Theory]
    [InlineData("John bought a car and sold it.")]
    [InlineData("The car was sold by John.")]
    [InlineData("John has sold the car.")]
    public async Task ASale_IsReadInEveryShape(string sentence) =>
        await Expect(await Told(sentence), "Does John own the car?", Verdicts.No);

    [Theory]
    [InlineData("John did not sell the truck.")]
    [InlineData("John wants to sell the truck.")]
    [InlineData("John will sell the truck.")]
    [InlineData("John is selling the truck.")]
    [InlineData("Maybe John sold the truck.")]
    [InlineData("Anna thinks John sold the truck.")]
    [InlineData("Anna said that John sold the truck.")]
    [InlineData("John tried to sell the truck.")]
    [InlineData("If John sold the truck, he is happy.")]
    public async Task OnlyAnEventThatHappened_ChangesAnything(string sentence)
    {
        var graph = await Told("John owns a truck.", sentence);
        await Expect(graph, "Does John own the truck?", Verdicts.Yes);
    }

    [Fact]
    public async Task AWeakSource_DoesNotEndWhatAStrongerOneSaid()
    {
        var graph = await Told("John owns the truck.");
        await graph.Say("John sold the truck.", "llm", 0.2, "assistant");
        await Expect(graph, "Does John own the truck?", Verdicts.Yes);
    }

    [Fact]
    public async Task AStatedDay_IsAskedAboutAsThatDay()
    {
        var graph = await Told("Anna was happy yesterday.");
        await Expect(graph, "Was Anna happy yesterday?", Verdicts.Yes);
        await Expect(graph, "Was Anna happy last year?", Verdicts.Unknown);
    }

    /// <summary>What is true of a kind has no date: tense does not hide it.</summary>
    [Fact]
    public async Task KindsKeepAnsweringInThePast()
    {
        var graph = await Told("Penguins are birds. Pingu is a penguin.");
        await Expect(graph, "Is Pingu a bird?", Verdicts.Yes);
        await Expect(graph, "Was Pingu a bird?", Verdicts.Yes);
    }

    [Fact]
    public async Task Grounding_TellsTheModelWhatIsNoLongerSo()
    {
        var graph = await Told("John owns a truck.", "John sold the truck.");
        var context = await graph.Query.BuildContextAsync("Tell me about John.");
        Assert.Contains(context.Facts, f => f.Line == "HAS: {John, truck}" && f.When == "until: \"John sold the truck.\"");
        Assert.Contains(context.Facts, f => f.Line == "NOT(HAS): {John, truck}" && f.When == "since: \"John sold the truck.\"");
        Assert.Empty(await graph.Query.GetHasAsync("John"));
    }

    [Theory]
    [InlineData("yesterday", "2025-12-31", "2026-01-01")]
    [InlineData("last week", "2025-12-22", "2025-12-29")]
    [InlineData("last month", "2025-12-01", "2026-01-01")]
    [InlineData("next year", "2027-01-01", "2028-01-01")]
    [InlineData("three days ago", "2025-12-29", "2025-12-30")]
    [InlineData("3 days ago", "2025-12-29", "2025-12-30")]
    [InlineData("two years ago", "2024-01-01", "2025-01-01")]
    public void TimeWords_ResolveFromTheMomentOfSpeaking(string key, string from, string to)
    {
        var days = FactTime.Resolve(key, TestGraph.Start.AddHours(9))!.Value;
        Assert.Equal((from, to), (days.From.ToString("yyyy-MM-dd"), days.To.ToString("yyyy-MM-dd")));
        Assert.Equal(DateTimeKind.Utc, days.From.Kind);
    }

    [Theory]
    [InlineData("recently")]
    [InlineData("many years ago")]
    [InlineData("99999999 days ago")]
    [InlineData(null)]
    public void VagueTimeWords_AreNotGivenADate(string? key) => Assert.Null(FactTime.Resolve(key, TestGraph.Start));
}

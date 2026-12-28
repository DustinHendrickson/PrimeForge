using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>Moving changes where someone is, and what was so before, and what was known when, can still be asked.</summary>
[Trait("Category", "Unit")]
public class PlaceHistoryTests
{
    private readonly TestGraph _graph = new();

    private async Task Say(string text)
    {
        await _graph.Say(text);
        _graph.Clock.Advance(TimeSpan.FromDays(10));
    }

    private async Task<Answer> Ask(string question, DateTime? asOf = null) =>
        (await _graph.Answerer.AskAsync(new AskRequest { Question = question, ConversationId = "t", KnownAsOf = asOf })).Answers.Single();

    private async Task Expect(string question, string expected)
    {
        var answer = await Ask(question);
        Assert.True(expected == (answer.Verdict == Verdicts.Answered ? answer.Text : answer.Verdict), $"{question} → expected {expected}, got {answer.Verdict}: {answer.Text}");
    }

    [Fact]
    public async Task MovingTwice_NowBeforeAndInBetween()
    {
        await Say("John lives in Ohio.");     // 1 January
        await Say("John moved to Texas.");    // 11 January
        await Say("John moved to Rome.");     // 21 January; now 31 January
        await Expect("Where is John?", "Rome");
        await Expect("Where does John live?", "Rome");
        await Expect("Where was John before?", "Texas");
        await Expect("Where did John live before?", "Texas");
        await Expect("Did John live in Ohio?", Verdicts.Yes);
        await Expect("Does John live in Ohio?", Verdicts.Unknown);
        await Expect("Where was John two weeks ago?", "Texas");
        await Expect("When did John stop living in Texas?", "by 2026-01-21");
    }

    [Theory]
    [InlineData("Rex went to the kitchen.", "kitchen")]
    [InlineData("Rex ran into the house.", "house")]
    [InlineData("Rex arrived in Rome.", "Rome")]
    [InlineData("Rex entered the house.", "house")]
    [InlineData("Dustin took Rex to the library.", "library")]
    [InlineData("Dustin put Rex in the box.", "box")]
    [InlineData("Rex left the garden.", Verdicts.Unknown)]
    [InlineData("Rex did not go to the kitchen.", "garden")]
    [InlineData("Rex wants to go to the kitchen.", "garden")]
    [InlineData("Rex will go to the kitchen.", "garden")]
    [InlineData("Dustin says that Rex went to the kitchen.", "garden")]
    [InlineData("Rex came to the conclusion.", "garden")]
    [InlineData("Rex left the bone.", "garden")]
    public async Task OnlyWhatHappened_ChangesWhereSomethingIs(string sentence, string where)
    {
        await _graph.Say("Rex is in the garden. " + sentence);
        await Expect("Where is Rex?", where);
    }

    [Fact]
    public async Task FromOnePlaceToAnother_AndBack()
    {
        await Say("Dustin moved from Ohio to Texas last year.");
        await Expect("Where was Dustin before?", "Ohio");
        await Say("Dustin moved to Rome.");
        await Expect("Where was Dustin before?", "Texas");
        await Say("Dustin came back to Ohio.");
        await Expect("Where is Dustin?", "Ohio");
        await Expect("Where was Dustin before?", "Rome");
    }

    [Fact]
    public async Task WhoWasThereBefore()
    {
        await Say("Anna went from the kitchen to the garden.");
        await Expect("Who was in the kitchen before?", "Anna");
        await Expect("Was Anna in the kitchen?", Verdicts.Yes);
        await Expect("Is Anna in the kitchen?", Verdicts.No);
        await Expect("Who is in the garden?", "Anna");
    }

    [Fact]
    public async Task AVisit_DoesNotChangeWhereSomeoneLives()
    {
        await Say("John lives in Ohio.");
        await Say("John went to the library.");
        await Expect("Where is John?", "library");
        await Expect("Where does John live?", "Ohio");
        await Expect("Does John live in Ohio?", Verdicts.Yes);
    }

    [Fact]
    public async Task OnePlaceInAnother_IsNoContradiction()
    {
        await Say("Austin is in Texas. Anna is in Texas.");
        await Say("Anna went to Austin.");
        await Expect("Is Anna in Texas?", Verdicts.Yes);
        await Say("Anna left Texas.");
        await Expect("Is Anna in Austin?", Verdicts.Unknown);
        await Expect("Is Anna in Texas?", Verdicts.No);
        await Expect("Is Austin in Texas?", Verdicts.Yes);
    }

    [Fact]
    public async Task LeavingTheGarden_IsNotLeavingTheCity()
    {
        await Say("The garden is in the city. Rex is in the garden.");
        await _graph.Say("Rex left the garden.");
        await Expect("Is the garden in the city?", Verdicts.Yes);
        await Expect("Is Rex in the city?", Verdicts.Unknown);
    }

    [Fact]
    public async Task TwoPlainStatements_BothStand()
    {
        await Say("John is in Texas.");
        await Say("John is in Austin.");
        await Expect("Where is John?", "Austin, Texas");
    }

    [Fact]
    public async Task WhenOwningStopped_AndWhatWasOwnedBefore()
    {
        await _graph.Say("John owns a truck. Maria bought a car last week.");
        await _graph.Say("John sold the truck yesterday.");
        await Expect("When did John stop owning the truck?", "yesterday (2025-12-31)");
        await Expect("What did John own before?", "truck");
        await Expect("What did Maria own before?", Verdicts.Unknown);
        Assert.StartsWith("last week", (await Ask("When did Maria start owning the car?")).Text);
        Assert.Equal(Verdicts.Unknown, (await Ask("When did Maria stop owning the car?")).Verdict);
    }

    [Fact]
    public async Task ATimeAfterAThing_IsNotPartOfTheThing()
    {
        await _graph.Say("Maria bought a car last week.");
        await Expect("What does Maria have?", "car");
        await Expect("When did Maria buy the car?", "last week");
    }

    [Fact]
    public async Task AsOf_NeverUsesLaterSentences()
    {
        var start = _graph.Clock.UtcNow;
        await Say("John owns a truck. John is in Ohio.");
        await Say("John sold the truck. John moved to Texas.");
        await Expect("Does John own the truck?", Verdicts.No);

        Assert.Equal(Verdicts.Yes, (await Ask("Does John own a truck?", start.AddDays(5))).Verdict);
        Assert.Equal("Ohio", (await Ask("Where is John?", start.AddDays(5))).Text);
        Assert.Equal("Texas", (await Ask("Where is John?", start.AddDays(15))).Text);
        Assert.Equal(Verdicts.Unknown, (await Ask("Where is John?", start.AddDays(-1))).Verdict);
    }

    [Fact]
    public async Task AsOf_HasTheConfidenceOfThen()
    {
        var start = _graph.Clock.UtcNow;
        await _graph.Reading.ReadAsync(new ReadRequest { Text = "Rex is a dog.", SourceId = "ann", ConversationId = "a" });
        _graph.Clock.Advance(TimeSpan.FromDays(2));
        await _graph.Reading.ReadAsync(new ReadRequest { Text = "Rex is a dog.", SourceId = "bill", ConversationId = "b" });
        Assert.True((await Ask("Is Rex a dog?", start.AddDays(1))).Confidence < (await Ask("Is Rex a dog?")).Confidence);
    }

    [Fact]
    public async Task TellingPeopleApart_UsesWhereTheyAreNow()
    {
        await Say("Dustin is a doctor. Dustin lives in Ohio.");
        await Say("Another Dustin is a teacher.");
        await Say("Dustin the doctor moved to Rome.");
        Assert.Contains("doctor, Rome", (await _graph.Identity.ListAsync("Dustin")).Select(e => e.Details));
    }
}

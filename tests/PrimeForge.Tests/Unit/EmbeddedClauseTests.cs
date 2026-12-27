using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>
/// A clause inside another clause is only as true as the word that embeds it. Each sentence here is one a careful reader
/// would not take as saying the "leak"; storing it as a plain fact would turn a true sentence into a false memory.
/// </summary>
public class EmbeddedClauseTests
{
    [Theory]
    [InlineData("It is not true that John owns a car.", "NOT(HAS): {John, car}", "HAS: {John, car}")]
    [InlineData("It is false that John owns a car.", "NOT(HAS): {John, car}", "HAS: {John, car}")]
    [InlineData("It is not true that John does not own a car.", "HAS: {John, car}", "NOT(HAS): {John, car}")]
    [InlineData("It is false that John does not own a car.", "HAS: {John, car}", "NOT(HAS): {John, car}")]
    [InlineData("It is possible that John owns a car.", "MAYBE(HAS): {John, car}", "HAS: {John, car}")]
    [InlineData("Dustin hopes that John is rich.", "WANT(DESCRIPTOR): {John, rich}", "DESCRIPTOR: {John, rich}")]
    [InlineData("Dustin heard that John is rich.", "SAY(DESCRIPTOR): {John, rich}", "DESCRIPTOR: {John, rich}")]
    [InlineData("Dustin claims that John is rich.", "SAY(DESCRIPTOR): {John, rich}", "DESCRIPTOR: {John, rich}")]
    [InlineData("Dustin denied that John is rich.", "SAY(NOT(DESCRIPTOR)): {John, rich}", "NOT(DESCRIPTOR): {John, rich}")]
    [InlineData("Dustin told Maria that John is rich.", "SAY(DESCRIPTOR): {John, rich}", "DESCRIPTOR: {John, rich}")]
    [InlineData("Dustin told him that John is rich.", "SAY(DESCRIPTOR): {John, rich}", "DESCRIPTOR: {John, rich}")]
    [InlineData("Dustin told the man that John is rich.", "SAY(DESCRIPTOR): {John, rich}", "DESCRIPTOR: {John, rich}")]
    [InlineData("John seems to be rich.", "MAYBE(DESCRIPTOR): {John, rich}", "DESCRIPTOR: {John, rich}")]
    [InlineData("Dustin tried to buy a car.", "WANT(BUY): {Dustin, car}", "BUY: {Dustin, car}")]
    [InlineData("Dustin refused to sell the car.", "NOT(SELL): {Dustin, car}", "SELL: {Dustin, car}")]
    [InlineData("Dustin did not manage to sell the car.", "NOT(SELL): {Dustin, car}", "SELL: {Dustin, car}")]
    public void EmbeddedClause_IsNotAssertedPlainly(string sentence, string expected, string leak) =>
        StoryStorageAssert.Check(new TestGraph().Compile(sentence), new List<string> { expected }, new List<string> { leak }, sentence);

    /// <summary>The other side: words that do assert what they embed must go on doing so.</summary>
    [Theory]
    [InlineData("Dustin knows that John is rich.", "DESCRIPTOR: {John, rich}")]
    [InlineData("It is true that John is rich.", "DESCRIPTOR: {John, rich}")]
    [InlineData("Dustin managed to buy a car.", "BUY: {Dustin, car}")]
    [InlineData("Dustin did not forget to feed the dog.", "FEED: {Dustin, dog}")]
    public void AssertingWords_StillAssert(string sentence, string expected) =>
        StoryStorageAssert.Check(new TestGraph().Compile(sentence), new List<string> { expected }, new List<string>(), sentence);

    /// <summary>"that" after a noun still opens a relative clause when the noun is not someone being told something.</summary>
    [Fact]
    public void RelativeClause_IsStillRead()
    {
        var read = new TestGraph().Compile("Dustin saw the dog that chased the cat.");
        StoryStorageAssert.Check(read, new List<string> { "CHASE: {dog, cat}" }, new List<string>(), "relative clause");
    }

    [Theory]
    [InlineData("No longer hungry, Rex slept.")]
    [InlineData("Not hungry, Rex slept.")]
    [InlineData("Rex slept, no longer hungry.")]
    public void NegatedAside_DoesNotNegateTheVerb(string sentence) =>
        StoryStorageAssert.Check(new TestGraph().Compile(sentence), new List<string> { "SLEEP: {Rex, story:sleep}" },
            new List<string> { "NOT(SLEEP): {Rex, story:sleep}", "DESCRIPTOR: {Rex, hungry}" }, sentence);

    /// <summary>An aside in the middle is not understood yet; it must at least leave nothing false.</summary>
    [Theory]
    [InlineData("Rex, no longer hungry, slept.")]
    [InlineData("Rex, not Max, slept.")]
    public void NegatedAsideInTheMiddle_StoresNothingFalse(string sentence) =>
        StoryStorageAssert.Check(new TestGraph().Compile(sentence), new List<string>(),
            new List<string> { "NOT(SLEEP): {Rex, story:sleep}", "DESCRIPTOR: {Rex, hungry}", "SLEEP: {Max, story:sleep}" }, sentence);

    /// <summary>After an ordinary verb "that" points at a thing, even when a whole clause follows.</summary>
    [Theory]
    [InlineData("Dustin fed that dog and it barked.", "FEED: {Dustin, dog}")]
    [InlineData("Dustin bought that car because he likes red cars.", "BUY: {Dustin, car}")]
    public void DemonstrativeThat_IsNotAClause(string sentence, string expected) =>
        StoryStorageAssert.Check(new TestGraph().Compile(sentence), new List<string> { expected }, new List<string>(), sentence);

    [Fact]
    public async Task DeniedClaim_AnswersNo_AndHopeAnswersNothing()
    {
        var graph = new TestGraph();
        await graph.Say("It is not true that John owns a car.");
        Assert.Equal("no", (await graph.Ask("Does John own a car?")).Verdict);
        await graph.Say("Maria hopes that Rex is rich.");
        Assert.Equal("unknown", (await graph.Ask("Is Rex rich?")).Verdict);
    }
}

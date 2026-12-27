using System.Text.Json;
using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>A sentence that can be read more than one way says so, stores only what every reading agrees on, and can be settled by a person.</summary>
public class InterpretationTests
{
    private const string Telescope = "Dustin saw the man with the telescope.";
    private const string Tired = "Anna told Maria that she was tired.";

    private static SentenceReading Read(string text) => new TestGraph().Compile(text).Sentences[^1];

    private static Task<Answer> Ask(TestGraph g, string question) => g.Ask(question);

    private static List<string> Stored(SentenceReading s) => s.Settled.Triples.Select(t => t.ToString()).ToList();

    // ------------------------------------------------------------------ choices

    [Theory]
    [InlineData(Tired, "she", "Anna|Maria")]
    [InlineData(Telescope, "with the telescope", "saw with the telescope|the man with the telescope")]
    [InlineData("Dustin saw the man in the garden.", "in the garden", "saw in the garden|the man in the garden")]
    [InlineData("The dog chased the cat. It was fast.", "it", "the cat|the dog")]
    [InlineData("John met Bill. He was happy.", "he", "Bill|John")]
    [InlineData("My mom called my sister. She was worried.", "she", "the mom|the sister")]
    [InlineData("Anna told Maria that her dog is old.", "her", "Anna|Maria")]
    public void EveryChoice_ListsAllItsReadings(string text, string words, string options)
    {
        var sentence = Read(text);
        var choice = Assert.Single(sentence.Interpretation!.Choices);
        Assert.Equal(words, choice.Words.ToLowerInvariant());
        Assert.Equal(options, string.Join("|", choice.Options.Select(o => o.Text).OrderBy(o => o, StringComparer.Ordinal)
            .OrderBy(o => options.IndexOf(o, StringComparison.Ordinal))));
        Assert.Equal(ChoiceStatuses.Open, choice.Status);
        Assert.NotEmpty(choice.Rule);
        Assert.Equal(choice.Options.Count, sentence.Interpretation.Variants.Count);
        Assert.All(sentence.Interpretation.Variants, v => Assert.DoesNotContain(v.Facts, f => Stored(sentence).Contains(f.ToString()) && f.Provenance.When == null));
    }

    [Theory]
    [InlineData("Dustin has a dog.")]
    [InlineData("Anna gave Maria her book.")] // Anna had it, Maria has it now, whosever it was called
    [InlineData("Dustin bought a car. It is red.")]
    [InlineData("Dustin lives in Ohio. He likes it.")]
    [InlineData("Penguins have flippers. They eat fish.")]
    [InlineData("My sister Anna met John. She was happy.")]
    [InlineData("Dustin cut the bread with a knife.")]
    [InlineData("Dustin put the book on the table.")]
    [InlineData("Dustin has a dog with brown hair.")]
    [InlineData("Dustin met Maria in Paris.")]
    [InlineData("The cup on the table is red.")]
    public void WhatOneRuleSettles_IsNotOpen(string text)
    {
        var sentence = Read(text);
        Assert.Null(sentence.Interpretation);
        Assert.Same(sentence.Result, sentence.Settled);
        Assert.DoesNotContain(sentence.Choices, c => c.Status == ChoiceStatuses.Open);
    }

    [Fact]
    public void Readings_AreTheSameEveryRun()
    {
        const string text = "Anna told Maria that she saw the man with the telescope. She was tired.";
        string Run() => JsonSerializer.Serialize(new TestGraph().Compile(text).Sentences.Select(s => s.Interpretation));
        Assert.Equal(Run(), Run());
        Assert.Equal(4, new TestGraph().Compile(text).Sentences[0].Interpretation!.Variants.Count);
    }

    [Fact]
    public void AnotherReading_SpeaksOfTheSameIndividuals()
    {
        var open = Read(Telescope).Interpretation!;
        var used = open.Variants[0].Facts.Single(f => f.Type == "INSTRUMENT").ResolvedObjectId;
        Assert.Equal(used, open.Variants[1].Facts.Single(f => f.Type == "HAS").ResolvedObjectId);
    }

    [Fact]
    public void APronounAfterAnOpenOne_IsNoSurer()
    {
        var read = new TestGraph().Compile("John met Bill. He was happy. He smiled.");
        Assert.NotNull(read.Sentences[1].Interpretation);
        Assert.NotNull(read.Sentences[2].Interpretation);
    }

    [Fact]
    public void ThePronounRepeatedInASentence_IsOneChoice()
    {
        var open = Read("John met Bill. He said that he was happy.").Interpretation!;
        Assert.Single(open.Choices);
        Assert.Equal(2, open.Variants.Count);
    }

    [Fact]
    public void TooManyReadings_HoldTheWholeSentence()
    {
        var sentence = Read("John met Bill and Tom and Max and Sam. He saw the man with the telescope in the garden near the house.");
        Assert.True(sentence.Interpretation!.TooMany);
        Assert.Empty(sentence.Settled.Triples);
        Assert.True(sentence.Interpretation.Variants.Count <= 24);
    }

    // ------------------------------------------------------------------ phrases

    [Theory]
    [InlineData("Dustin put the book on the table.", "TOUCH: {book, table}", "TOUCH: {Dustin, table}")]
    [InlineData("Dustin has a dog with brown hair.", "HAS: {dog, hair}", "INSTRUMENT: {story:have, hair}")]
    [InlineData("Rex is a dog with brown hair.", "HAS: {Rex, hair}", "INSTRUMENT: {story:be, hair}")]
    [InlineData("The man with the telescope is tall.", "HAS: {man, telescope}", "INSTRUMENT: {story:be, telescope}")]
    [InlineData("The cup on the table is red.", "TOUCH: {cup, table}", "TOUCH: {table, cup}")]
    [InlineData("Dustin saw the man in the garden.", "SEE: {Dustin, man}", "INSIDE: {Dustin, garden}")]
    public void APhrase_SaysWhatItIsAbout(string text, string stored, string not)
    {
        var facts = Stored(Read(text));
        Assert.Contains(stored, facts);
        Assert.DoesNotContain(not, facts);
    }

    [Fact]
    public void WordsWithNoPlace_AreReported()
    {
        Assert.Empty(Read("Dustin has a dog named Rex.").Unread);
        Assert.Equal(new[] { "Max", "slept" }, Read("Rex, not Max, slept.").Unread);
    }

    // ------------------------------------------------------------------ memory, answers, resolving

    [Fact]
    public async Task ReadAskResolveAskAgain_AndChangeOnesMind()
    {
        var g = new TestGraph();
        var open = (await g.Say(Telescope)).Sentences[0].Interpretation!;
        var said = open.RecordedAt;
        Assert.Equal("", string.Join(" ", g.Repository.AllEdges().Where(e => e.Type is "HAS" or "INSTRUMENT" && e.Sources.Count > 0).Select(e => e.Id)));
        Assert.Equal(Verdicts.Yes, (await Ask(g, "Did Dustin see the man?")).Verdict);

        var before = await Ask(g, "Does the man have a telescope?");
        Assert.Equal(Verdicts.Depends, before.Verdict);
        Assert.Equal(2, before.Readings.Count);
        Assert.Contains(before.Readings, r => r.Verdict == Verdicts.Yes && r.If.Contains("the man with the telescope"));
        Assert.All(before.Readings, r => Assert.Equal(open.Id, r.InterpretationId));

        g.Clock.Advance(TimeSpan.FromDays(1));
        var choice = open.Choices[0];
        var noun = choice.Options.Single(o => o.Id != "verb").Id;
        var settled = await g.Interpreter.ResolveAsync(open.Id, choice.Id, noun, "dustin");
        Assert.False(settled.IsOpen);
        Assert.Empty(g.Interpreter.List());
        var after = await Ask(g, "Does the man have a telescope?");
        Assert.Equal(Verdicts.Yes, after.Verdict);
        var source = after.Evidence.SelectMany(e => e.Assertions).Single(a => a.ChosenBy != null);
        Assert.Equal("dustin", source.ChosenBy);
        Assert.Equal(said, source.RecordedAt);

        await g.Interpreter.ResolveAsync(open.Id, choice.Id, "verb", "dustin");
        Assert.Equal(Verdicts.Unknown, (await Ask(g, "Does the man have a telescope?")).Verdict);
        Assert.Contains(g.Repository.AllEdges(), e => e.Type == "INSTRUMENT");

        await g.Interpreter.ResolveAsync(open.Id, choice.Id, null, "dustin");
        Assert.Equal(Verdicts.Depends, (await Ask(g, "Does the man have a telescope?")).Verdict);
        Assert.Equal("", string.Join(" ", g.Repository.AllEdges().Where(e => e.Type is "HAS" or "INSTRUMENT" && e.Sources.Count > 0).Select(e => e.Id)));
    }

    [Fact]
    public async Task WhoWasTired_NamesBothReadings()
    {
        var g = new TestGraph();
        await g.Say("John met Bill. He was tired.");
        var who = await Ask(g, "Who was tired?");
        Assert.Equal(Verdicts.Depends, who.Verdict);
        Assert.Contains("John", who.Text);
        Assert.Contains("Bill", who.Text);

        var reported = new TestGraph();
        await reported.Say(Tired);
        var anna = await Ask(reported, "Was Anna tired?");
        Assert.Equal(Verdicts.Unknown, anna.Verdict);
        Assert.Equal(2, anna.Readings.Count);
    }

    [Fact]
    public async Task TakingAChoiceBack_LeavesWhatOthersSaid()
    {
        var g = new TestGraph();
        await g.Say("Bill is tired.");
        var open = (await g.Say("John met Bill. He is tired.")).Sentences[1].Interpretation!;
        var bill = open.Choices[0].Options.Single(o => o.Text == "Bill").Id;
        await g.Interpreter.ResolveAsync(open.Id, open.Choices[0].Id, bill, "user");
        await g.Interpreter.ResolveAsync(open.Id, open.Choices[0].Id, null, "user");
        Assert.Single((await g.RequiredEdge("bill", "DESCRIPTOR", "tired")).Sources);
    }

    [Fact]
    public async Task ResolvingWhatIsNotThere_IsRefusedAndChangesNothing()
    {
        var g = new TestGraph();
        var open = (await g.Say(Telescope)).Sentences[0].Interpretation!;
        await Assert.ThrowsAsync<ArgumentException>(() => g.Interpreter.ResolveAsync("nothing", "x", "y", "user"));
        await Assert.ThrowsAsync<ArgumentException>(() => g.Interpreter.ResolveAsync(open.Id, "x", "verb", "user"));
        await Assert.ThrowsAsync<ArgumentException>(() => g.Interpreter.ResolveAsync(open.Id, open.Choices[0].Id, "y", "user"));
        Assert.Single(g.Interpreter.List());
    }

    [Fact]
    public async Task AnOpenSentence_SurvivesARestart()
    {
        var file = Path.Combine(Path.GetTempPath(), $"primeforge-{Guid.NewGuid():N}.jsonl");
        try
        {
            var g = new TestGraph();
            var open = (await g.Say(Telescope)).Sentences[0].Interpretation!;
            new InterpretationStore(file).Save(open);
            File.AppendAllText(file, "{\"Id\":\"cut sh");

            var again = new InterpretationStore(file);
            var service = new InterpretationService(again, g.Service, g.Repository, g.Clock);
            await service.ResolveAsync(open.Id, open.Choices[0].Id, open.Choices[0].Options[1].Id, "user");
            Assert.Contains(g.Repository.AllEdges(), e => e.Type == "HAS" && e.Sources[0].Provenance!.InterpretationId == open.Id);
            Assert.Empty(new InterpretationStore(file).Open());
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task ATurn_AsksWhichWasMeant()
    {
        var g = new TestGraph();
        var turn = await g.Sidecar.ReadUserTurnAsync(new TurnRequest { ConversationId = "c", Text = Telescope });
        var sentence = Assert.Single(turn.Sentences);
        Assert.Equal(TurnActions.Remembered, sentence.Action);
        Assert.Equal(2, sentence.Unclear!.Choices[0].Options.Count);
        Assert.Contains("the man with the telescope", turn.Grounding);
    }
}

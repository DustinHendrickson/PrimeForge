using System.Diagnostics;
using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>A name is a label many can share: who is meant is looked up, and focus helps decide it.</summary>
public class IdentityTests
{
    private readonly TestGraph _graph = new();

    private Task<ReadResult> Say(string text, string conversation = "t") =>
        _graph.Reading.ReadAsync(new ReadRequest { Text = text, SourceId = "ann", ConversationId = conversation });

    private async Task<Answer> Ask(string question, string conversation = "t") =>
        (await _graph.Answerer.AskAsync(new AskRequest { Question = question, SpeakerId = "ann", ConversationId = conversation })).Answers.Single();

    private static Choice? NameChoice(ReadResult read, int sentence = 0) => read.Sentences[sentence].Choices.FirstOrDefault(c => c.Kind == ChoiceKinds.Name);

    private async Task<(string Doctor, string Teacher)> TwoDustins()
    {
        await Say("Dustin is a doctor. Dustin lives in Ohio.", "a");
        await Say("Another Dustin is a teacher. He lives in Texas.", "a");
        var all = await _graph.Identity.ListAsync("Dustin");
        return (all.Single(e => e.Details.Contains("doctor")).Id, all.Single(e => e.Details.Contains("teacher")).Id);
    }

    [Fact]
    public async Task TwoWithOneName_AreKeptApart()
    {
        var (doctor, teacher) = await TwoDustins();
        Assert.Equal("dustin", doctor);
        Assert.NotEqual(doctor, teacher);

        Assert.Equal("Ohio", (await Ask("Where does Dustin the doctor live?", "b")).Text);
        Assert.Equal("Texas", (await Ask("Where does Dustin the teacher live?", "c")).Text);
        Assert.Equal(Verdicts.Unknown, (await Ask("Does the doctor live in Texas?", "a")).Verdict);
        Assert.Equal(Verdicts.Unknown, (await Ask("Is Dustin the doctor a teacher?", "d")).Verdict);
        Assert.Contains("teacher", (await Ask("Who lives in Texas?", "e")).Items.Single().Name);
    }

    [Fact]
    public async Task TheOnlyOneKnown_IsAssumed_AndSaidToBe()
    {
        await Say("Dustin is a doctor.", "a");
        var read = await Say("Dustin is tired.", "b");
        var choice = NameChoice(read)!;
        Assert.True(choice.Assumed);
        Assert.Equal("dustin", choice.Chosen);
        var fact = (await _graph.Repository.GetEdgesForNodeAsync("dustin")).Single(e => e.ToNodeId == "tired");
        Assert.Contains("the only Dustin known", fact.Sources.Single().Provenance!.Assumed);

        // A place needs no such remark
        await Say("Anna lives in Rome.", "a");
        Assert.Null(NameChoice(await Say("Bill lives in Rome.", "c")));

        // Once assumed, the conversation goes on about him without assuming again
        Assert.Null(NameChoice(await Say("Dustin is old.", "b")));
    }

    [Fact]
    public async Task ADescriptionThatDoesNotFit_IsAsked_NotAssumed()
    {
        await Say("Dustin is a doctor.", "a");
        var read = await Say("My brother Dustin is tired.", "b");
        var choice = NameChoice(read)!;
        Assert.Equal(ChoiceStatuses.Open, choice.Status);
        Assert.Equal(new[] { "Dustin (doctor)", "another Dustin" }, choice.Options.Select(o => o.Text));
        Assert.DoesNotContain(await _graph.Repository.GetEdgesForNodeAsync("dustin"), e => e.ToNodeId == "tired");
        // Whoever he is, it is the Dustin just spoken of who is tired; whether that one is a doctor depends
        Assert.Equal(Verdicts.Yes, (await Ask("Is Dustin tired?", "b")).Verdict);
        Assert.Equal(Verdicts.Depends, (await Ask("Is Dustin a doctor?", "b")).Verdict);
    }

    [Fact]
    public async Task OneAnswer_SettlesEveryLaterMention_AndCanBeTakenBack()
    {
        await Say("Dustin is a doctor.", "a");
        var read = await Say("My brother Dustin is a teacher. Dustin lives in Texas. He is tired.", "b");
        Assert.All(read.Sentences, s => Assert.NotNull(s.Interpretation));
        var asked = NameChoice(read)!;
        var other = asked.Options.Single(o => o.Text == "another Dustin").Id;

        await _graph.Interpreter.ResolveAsync(read.Sentences[0].SentenceId, asked.Id, other, "ann");
        Assert.Empty(_graph.Interpretations.Open());
        var his = await _graph.Repository.GetEdgesForNodeAsync(other);
        foreach (var said in new[] { "teacher", "texas", "tired" }) Assert.Contains(his, e => e.ToNodeId == said);
        Assert.DoesNotContain(await _graph.Repository.GetEdgesForNodeAsync("dustin"), e => e.ToNodeId is "teacher" or "texas" or "tired");

        // The conversation knows it too
        Assert.Null((await Say("He is happy.", "b")).Sentences[0].Interpretation);
        Assert.Contains(await _graph.Repository.GetEdgesForNodeAsync(other), e => e.ToNodeId == "happy");

        await _graph.Interpreter.ResolveAsync(read.Sentences[0].SentenceId, asked.Id, null, "ann");
        Assert.Equal(3, _graph.Interpretations.Open().Count);
        Assert.DoesNotContain(await _graph.Repository.GetEdgesForNodeAsync(other), e => e.ToNodeId is "teacher" or "texas" or "tired" && e.Sources.Count > 0);
    }

    [Fact]
    public async Task WhatIsInFocus_DecidesWhoIsMeant()
    {
        var (doctor, teacher) = await TwoDustins();
        await Say("Dustin the doctor likes Maria.", "x");
        await Say("Dustin the teacher likes Paul.", "y");

        Assert.Equal(doctor, NameChoice(await Say("Maria is happy. Dustin is happy.", "m"), 1)!.Chosen);
        Assert.Equal(teacher, NameChoice(await Say("Paul is happy. Dustin is happy.", "p"), 1)!.Chosen);
        Assert.Equal(ChoiceStatuses.Open, NameChoice(await Say("Rex is happy. Dustin is old.", "r"), 1)!.Status);
    }

    [Fact]
    public async Task BeingBetterKnown_DecidesNothing()
    {
        await TwoDustins();
        foreach (var i in Enumerable.Range(0, 10)) await Say("Dustin the doctor is tired. Dustin the doctor likes music.", $"known{i}");
        Assert.Equal(ChoiceStatuses.Open, NameChoice(await Say("Dustin is old.", "new"))!.Status);
    }

    [Fact]
    public async Task AQuestion_IsNeverOfferedSomeoneNew()
    {
        await TwoDustins();
        var answer = await Ask("Where does Dustin live?", "new");
        Assert.Equal(Verdicts.Depends, answer.Verdict);
        Assert.Equal(new[] { "Ohio", "Texas" }, answer.Readings.Select(r => r.Text).OrderBy(t => t));
        Assert.DoesNotContain(answer.Readings, r => r.If.Contains("another"));
    }

    [Fact]
    public async Task SplitAndJoin_MoveWhatWasSaid_AndCanBeUndone()
    {
        await Say("Dustin is a doctor.", "a");
        var read = await Say("Dustin lives in Texas. Dustin is tired.", "b");
        var other = await _graph.Identity.SplitAsync("dustin", read.Sentences[0].SentenceId, "ann");

        Assert.Equal(new[] { "doctor" }, await Known("dustin"));
        Assert.Equal(new[] { "texas", "tired" }, await Known(other.Id));
        // The conversation goes on about the one it was about
        await Say("Dustin is old.", "b");
        Assert.Contains("old", await Known(other.Id));

        var joined = await _graph.Identity.JoinAsync("dustin", other.Id, "ann");
        Assert.Equal(new[] { other.Id }, joined.JoinedFrom);
        Assert.Equal(new[] { "doctor", "old", "texas", "tired" }, await Known("dustin"));
        Assert.True(NameChoice(await Say("Dustin is happy.", "c"))!.Assumed);

        await _graph.Identity.SeparateAsync("dustin", other.Id, "ann");
        Assert.Equal(new[] { "doctor", "happy" }, await Known("dustin"));
        Assert.Equal(new[] { "old", "texas", "tired" }, await Known(other.Id));
    }

    [Fact]
    public async Task EvenAnotherDustin_CanTurnOutToBeTheSame()
    {
        var (doctor, teacher) = await TwoDustins();
        await _graph.Identity.JoinAsync(doctor, teacher, "ann");
        Assert.Equal(doctor, Assert.Single(await _graph.Identity.ListAsync("Dustin")).Id);
        Assert.Equal(new[] { "doctor", "ohio", "teacher", "texas" }, await Known(doctor));
        await _graph.Identity.SeparateAsync(doctor, teacher, "ann");
        Assert.Equal(2, (await _graph.Identity.ListAsync("Dustin")).Count);
    }

    [Fact]
    public async Task ImpossibleCorrections_AreRefused()
    {
        await Say("Dustin is a doctor. Anna is a doctor.", "a");
        await Assert.ThrowsAsync<ArgumentException>(() => _graph.Identity.JoinAsync("dustin", "anna", "ann"));
        await Assert.ThrowsAsync<ArgumentException>(() => _graph.Identity.SplitAsync("dustin", "nonsense", "ann"));
        await Assert.ThrowsAsync<ArgumentException>(() => _graph.Identity.SeparateAsync("dustin", "anna", "ann"));
        await Say("Another Dustin met Dustin the doctor.", "b");
        var other = (await _graph.Identity.ListAsync("Dustin")).Single(e => e.Id != "dustin");
        await Assert.ThrowsAsync<ArgumentException>(() => _graph.Identity.JoinAsync("dustin", other.Id, "ann"));
    }

    [Fact]
    public async Task ThousandsWithOneName_AreStillToldApartQuickly()
    {
        for (var i = 0; i < 3000; i++)
            await _graph.Service.AssertEdgeAsync(new SemanticNode { Id = i == 0 ? "dustin" : $"dustin#d{i}", Name = "Dustin", Scope = EdgeScope.Instance },
                new SemanticNode { Id = $"town{i}", Name = $"Town{i}", Scope = EdgeScope.Instance }, "BE_SOMEWHERE", new EdgeSource { SourceId = "ann", Timestamp = _graph.Clock.UtcNow });
        var watch = Stopwatch.StartNew();
        Assert.Equal("dustin#d1234", NameChoice(await Say("Dustin from Town1234 is tired."))!.Chosen);
        var open = NameChoice(await Say("Dustin is old.", "new"))!;
        Assert.Equal(ChoiceStatuses.Open, open.Status);
        Assert.InRange(open.Options.Count, 2, 7);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task HeCanBeWhoTheTalkIsAbout_ThoughTheLastSentenceWasNot()
    {
        var read = await Say("Dustin is a doctor. Dustin lives in Ohio. Bill called. He is happy.");
        var he = read.Sentences[3].Choices.Single(c => c.Kind == ChoiceKinds.Pronoun);
        Assert.Equal(new[] { "Bill", "Dustin" }, he.Options.Select(o => o.Text).OrderBy(t => t));
        Assert.Equal(ChoiceStatuses.Open, he.Status);
    }

    [Fact]
    public async Task TheSameTalk_IsReadTheSameWayEveryTime()
    {
        async Task<string> Run()
        {
            var graph = new TestGraph();
            var lines = new List<string>();
            foreach (var text in new[] { "Dustin is a doctor. Another Dustin is a teacher.", "Dustin met Maria.", "My brother Dustin is tired. He is old." })
                foreach (var s in (await graph.Say(text)).Sentences)
                    lines.AddRange(s.Choices.Select(c => $"{s.Text}{c.Words}{c.Status}{c.Rule}{string.Join('/', c.Options.Select(o => o.Text))}"));
            return string.Join('\n', lines);
        }
        Assert.Equal(await Run(), await Run());
    }

    private async Task<string[]> Known(string id) => (await _graph.Repository.GetEdgesForNodeAsync(id))
        .Where(e => e.FromNodeId == id && Identities.Tells(e) && !e.ToNodeId.StartsWith("story:")).Select(e => e.ToNodeId).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToArray();
}

public class FocusTests
{
    [Fact]
    public void HoldsSevenThings_TheFaintestLeavesFirst()
    {
        var focus = new Focus();
        for (var i = 0; i < 12; i++)
        {
            focus.Next();
            focus.Touch($"n{i}", $"N{i}", 1, i);
            Assert.True(focus.Slots.Count <= 7);
        }
        Assert.Equal("n11", focus.Slots[0].Id);
        Assert.Null(focus.Find("n0"));
    }

    [Fact]
    public void FadesUnlessMentionedAgain()
    {
        var focus = new Focus();
        focus.Touch("a", "A", 1, 1);
        focus.Touch("b", "B", 1, 1);
        for (var i = 2; i < 12; i++) { focus.Next(); focus.Touch("a", "A", 0.6, i); }
        Assert.Null(focus.Find("b"));
        Assert.InRange(focus.Of("a"), 1, 2);
    }

    [Fact]
    public void ALookInACopy_ChangesNothing()
    {
        var discourse = new DiscourseContext("d");
        discourse.Focus.Touch("a", "A", 1, 1);
        discourse.Snapshot().Focus.Touch("b", "B", 1, 1);
        Assert.Null(discourse.Focus.Find("b"));
    }
}

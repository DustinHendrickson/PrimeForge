using Xunit;

namespace PrimeForge.Tests.Unit;

[Trait("Category", "Unit")]
public class QuestionAnswererTests
{
    private static async Task<Answer> Expect(TestGraph graph, string question, string verdict)
    {
        var answer = await graph.Ask(question);
        if (answer.Verdict != verdict) throw new Xunit.Sdk.XunitException($"{question} → expected {verdict}\n{Dump(answer)}");
        return answer;
    }

    private static async Task<Answer> ExpectItems(TestGraph graph, string question, params string[] names)
    {
        var answer = await graph.Ask(question);
        var got = answer.Items.Select(i => i.Name).ToList();
        if (answer.Verdict != Verdicts.Answered || names.Any(n => !got.Contains(n, StringComparer.OrdinalIgnoreCase)))
            throw new Xunit.Sdk.XunitException($"{question} → expected {string.Join(", ", names)}\n{Dump(answer)}");
        return answer;
    }

    private static string Dump(Answer a) =>
        $"  verdict: {a.Verdict} ({a.Confidence:0.###})\n  text: {a.Text}\n  goals: {string.Join(" | ", a.Goals)}\n"
        + $"  items: {string.Join(", ", a.Items.Select(i => $"{i.Name} [{i.Relation}, {i.Polarity}{(i.Inferred ? ", inferred" : "")}]"))}\n"
        + $"  evidence:\n    {string.Join("\n    ", a.Evidence.Select(e => $"{e.Line} ({e.Rule}, {e.Polarity})"))}\n"
        + $"  context: {string.Join(" | ", a.Context.Select(e => e.Line))}";

    // ------------------------------------------------------------------ yes / no

    [Fact]
    public async Task IsQuestions_FollowTheKindHierarchy()
    {
        var g = new TestGraph();
        await g.Say("Sundance is a dog. Dogs are animals.");

        var direct = await Expect(g, "Is Sundance a dog?", Verdicts.Yes);
        Assert.Contains(direct.Evidence, e => e.Line == "IS: {Sundance, dog}");

        var inferred = await Expect(g, "Is Sundance an animal?", Verdicts.Yes);
        Assert.Contains(inferred.Evidence, e => e.Line == "IS: {Sundance, dog}" && e.Rule == "subsumption");
        Assert.Contains(inferred.Evidence, e => e.Line == "KIND: {dog, animal}");
        // Both edges must hold, so the answer is no surer than the two together
        var dog = await g.RequiredEdge("Sundance", "IS", "dog");
        var animal = await g.RequiredEdge("dog", "KIND", "animal");
        Assert.Equal(dog.Confidence * animal.Confidence, inferred.Confidence, 6);

        await Expect(g, "Are dogs animals?", Verdicts.Yes);
        await Expect(g, "Is Sundance a cat?", Verdicts.Unknown);
    }

    [Fact]
    public async Task Negations_AnswerNo_AndDeniedKindsCoverEveryMember()
    {
        var g = new TestGraph();
        await g.Say("Anna is not a cat. Sundance is a dog. Dogs are not cats.");

        var anna = await Expect(g, "Is Anna a cat?", Verdicts.No);
        Assert.Contains(anna.Evidence, e => e.Line == "NOT(IS): {Anna, cat}" && e.Polarity == "negative");

        var sundance = await Expect(g, "Is Sundance a cat?", Verdicts.No);
        Assert.Contains(sundance.Evidence, e => e.Line == "NOT(KIND): {dog, cat}" && e.Rule == "inherited");
    }

    [Fact]
    public async Task Possession_MatchesMembersOfTheAskedKind()
    {
        var g = new TestGraph();
        await g.Say("Dustin has a dog named Rex. Dustin does not have a car.");

        var dog = await Expect(g, "Does Dustin have a dog?", Verdicts.Yes);
        Assert.Contains(dog.Evidence, e => e.Line == "HAS: {Dustin, Rex}");
        Assert.Contains(dog.Evidence, e => e.Line == "IS: {Rex, dog}");

        await Expect(g, "Does Dustin have a car?", Verdicts.No);
        await Expect(g, "Does Dustin have a cat?", Verdicts.Unknown);
    }

    [Fact]
    public async Task Descriptors_UseAdjectiveMeanings()
    {
        var g = new TestGraph();
        await g.Say("Rex is huge.");

        await Expect(g, "Is Rex big?", Verdicts.Yes);
        var small = await Expect(g, "Is Rex small?", Verdicts.No);
        Assert.Contains(small.Evidence, e => e.Rule == "opposite");
    }

    [Fact]
    public async Task Inheritance_MostSpecificKindWins()
    {
        var g = new TestGraph();
        await g.Say("Birds can fly. Penguins are birds. Penguins cannot fly. Tweety is a bird. Pingu is a penguin.");

        var tweety = await Expect(g, "Can Tweety fly?", Verdicts.Yes);
        Assert.Contains(tweety.Evidence, e => e.Line == "IS: {Tweety, bird}");

        // Penguins (one step up) override birds (two steps up)
        var pingu = await Expect(g, "Can Pingu fly?", Verdicts.No);
        Assert.Contains(pingu.Evidence, e => e.Line == "IS: {Pingu, penguin}");
        Assert.DoesNotContain(pingu.Evidence, e => e.Line.Contains("{penguin, bird}"));
        Assert.Equal("No: IS: {Pingu, penguin}; penguin cannot fly", pingu.Text);
    }

    [Fact]
    public async Task PropertiesOfAKind_HoldForItsMembers()
    {
        var g = new TestGraph();
        await g.Say("Dogs have four legs. Sundance is a dog.");

        var legs = await Expect(g, "Does Sundance have legs?", Verdicts.Yes);
        Assert.Contains(legs.Evidence, e => e.Line == "HAS: {dog, leg}" && e.Rule == "inherited");
        Assert.Contains(legs.Evidence, e => e.Line == "IS: {Sundance, dog}");
    }

    [Fact]
    public async Task Events_AreMatchedAgainstStories()
    {
        var g = new TestGraph();
        await g.Say("Rex ate the bone yesterday. Rex did not sleep.");

        await Expect(g, "Did Rex eat?", Verdicts.Yes);
        await Expect(g, "Did Rex eat the bone?", Verdicts.Yes);
        await Expect(g, "Did Rex sleep?", Verdicts.No);
        await Expect(g, "Did Sundance eat?", Verdicts.Unknown);
    }

    [Fact]
    public async Task ReportedSpeech_IsContextNotEvidence()
    {
        var g = new TestGraph();
        await g.Say("Dustin thinks that Sundance is a cat.");

        var answer = await Expect(g, "Is Sundance a cat?", Verdicts.Unknown);
        Assert.Contains(answer.Context, e => e.Line == "THINK(IS): {Sundance, cat}" && e.Polarity == "reported");
        Assert.Empty(answer.Evidence);
    }

    [Fact]
    public async Task DisagreeingSources_AreConflicting()
    {
        var g = new TestGraph();
        await g.Say("Rex is big.", sourceId: "alice");
        await g.Say("Rex is not big.", sourceId: "bob");

        var answer = await Expect(g, "Is Rex big?", Verdicts.Conflicting);
        Assert.Contains(answer.Evidence, e => e.Polarity == "positive");
        Assert.Contains(answer.Evidence, e => e.Polarity == "negative");
    }

    [Fact]
    public async Task Hedges_AnswerMaybe_AndSomeAnswersPartly()
    {
        var g = new TestGraph();
        await g.Say("Rex might be angry. Some dogs have spots.");

        await Expect(g, "Is Rex angry?", Verdicts.Maybe);
        await Expect(g, "Do dogs have spots?", Verdicts.Partly);
    }

    // ------------------------------------------------------------------ wh

    [Fact]
    public async Task WhatAndWho_ReturnTheBoundNodes()
    {
        var g = new TestGraph();
        await g.Say("Dustin has a dog named Rex. Dustin has brown hair. Rex chased a cat. Sundance is a dog. Dogs are animals.");

        await ExpectItems(g, "What does Dustin have?", "Rex", "brown hair");
        await ExpectItems(g, "Who has a dog?", "Dustin");
        await ExpectItems(g, "Who chased the cat?", "Rex");
        await ExpectItems(g, "What did Rex chase?", "cat");

        var what = await ExpectItems(g, "What is Sundance?", "dog", "animal");
        Assert.Equal("dog", what.Items[0].Name);
        Assert.True(what.Items.Single(i => i.Name == "animal").Inferred);
    }

    [Fact]
    public async Task Where_FollowsContainment()
    {
        var g = new TestGraph();
        await g.Say("Rex is in the garden. The garden is in the city.");

        var answer = await ExpectItems(g, "Where is Rex?", "garden", "city");
        Assert.Equal("garden", answer.Items[0].Name);
        Assert.Equal("INSIDE", answer.Items[0].Relation);
        Assert.True(answer.Items.Single(i => i.Name == "city").Inferred);

        await Expect(g, "Is Rex in the city?", Verdicts.Yes);

        // BE_SOMEWHERE and INSIDE come from one sentence: one piece of evidence, not two independent ones
        var who = await ExpectItems(g, "Who is in the garden?", "Rex");
        Assert.Equal(g.Config.UserReliability, who.Confidence, 6);
    }

    [Fact]
    public async Task When_ReadsTheTimeOfTheStoryTheFactCameFrom()
    {
        var g = new TestGraph();
        await g.Say("Rex ate the bone yesterday.");

        await ExpectItems(g, "When did Rex eat the bone?", "yesterday");
        await ExpectItems(g, "When did Rex eat?", "yesterday");
    }

    [Fact]
    public async Task Why_FollowsBecause()
    {
        var g = new TestGraph();
        await g.Say("Rex is angry because the cat bit him.");

        var answer = await g.Ask("Why is Rex angry?");
        Assert.True(answer.Verdict == Verdicts.Answered, Dump(answer));
        Assert.Contains("bite", answer.Items[0].Name);
        Assert.Equal("BECAUSE", answer.Items[0].Relation);
    }

    // ------------------------------------------------------------------ reading context

    [Fact]
    public async Task Questions_ResolvePronounsInTheirConversation()
    {
        var g = new TestGraph();
        await g.Say("Dustin has a dog. The dog is brown.");

        await Expect(g, "Is it brown?", Verdicts.Yes);
        await Expect(g, "Is Dustin's dog brown?", Verdicts.Yes);
    }

    [Fact]
    public async Task Asking_WritesNothing_AndLeavesTheConversationAlone()
    {
        var g = new TestGraph();
        await g.Say("Dustin has a dog.");
        var edges = g.Repository.AllEdges().Select(e => (e.Id, e.AccessHistory.Count)).ToList();
        var mentions = g.Discourses.Find("t")!.Mentions.Count;

        await g.Ask("Does Dustin have a cat?");
        await g.Ask("What does Dustin have?");

        Assert.Equal(edges, g.Repository.AllEdges().Select(e => (e.Id, e.AccessHistory.Count)).ToList());
        Assert.Equal(mentions, g.Discourses.Find("t")!.Mentions.Count);

        // "It" still means the dog, not a cat the question mentioned
        var read = await g.Say("It is brown.");
        Assert.Contains(read.Sentences[0].Result.Triples, t => t.Type == "DESCRIPTOR" && t.ResolvedSubjectId.StartsWith("dog#"));
    }

    [Fact]
    public async Task Reinforce_StrengthensTheDecidingEdges_NotTheirConfidence()
    {
        var g = new TestGraph();
        await g.Say("Sundance is a dog.");
        var before = await g.RequiredEdge("Sundance", "IS", "dog");

        g.Clock.Advance(TimeSpan.FromMinutes(1));
        await g.Ask("Is Sundance a dog?", reinforce: true);

        var after = await g.RequiredEdge("Sundance", "IS", "dog");
        Assert.Equal(before.AccessHistory.Count + 1, after.AccessHistory.Count);
        Assert.Equal(ReinforcementSignal.SuccessfulUse, after.AccessHistory[^1].Signal);
        Assert.Equal(before.Confidence, after.Confidence);
    }

    [Fact]
    public async Task LlmClaims_AnswerWithLowConfidence()
    {
        var g = new TestGraph();
        await g.Say("Sundance is a wolf.", sourceId: "model", role: "llm");

        var answer = await Expect(g, "Is Sundance a wolf?", Verdicts.Yes);
        Assert.Equal(g.Config.LlmReliability, answer.Confidence, 6);
        Assert.Contains("model", answer.Evidence.Single().Sources);
    }

    // ------------------------------------------------------------------ reading fixes the questions needed

    [Theory]
    [InlineData("Did Rex eat?", "eat", "VB")]
    [InlineData("Can dogs swim?", "swim", "VB")]
    [InlineData("Has Rex eaten?", "eaten", "VBN")]
    [InlineData("Is Rex sleeping?", "sleeping", "VBG")]
    [InlineData("Does Rex like cats?", "like", "VB")]
    [InlineData("Rex does not like cats.", "like", "VB")]
    public void InvertedAuxiliaries_LeaveTheMainVerbAVerb(string sentence, string verb, string tag)
    {
        var tree = new SyntaxParser(new Tokenizer()).ParseSentences(new Normalizer().Normalize(sentence)).Single();
        Assert.Contains($"{verb}/{tag}", tree.ToString());
    }

    [Theory]
    [InlineData("Who has a dog?", "QUESTION(HAS): {someone, dog}")]
    [InlineData("Who is happy?", "QUESTION(DESCRIPTOR): {someone, happy}")]
    [InlineData("What has four legs?", "QUESTION(HAS): {something, leg}")]
    public void WhSubjects_StayTheSubject(string question, string expected)
    {
        StoryStorageAssert.Check(new TestGraph().Compile(question), new[] { expected }, Array.Empty<string>(), question);
    }

    [Fact]
    public void StatedPossessions_AreWhatPossessivesLaterReferTo()
    {
        var read = new TestGraph().Compile("Dustin has a dog named Rex. Dustin's dog is brown. Dustin has brown hair. Dustin's hair is long.");
        var triples = read.Sentences.SelectMany(s => s.Result.Triples).ToList();

        Assert.Contains(triples, t => t.Type == "DESCRIPTOR" && t.ResolvedSubjectId == "rex" && t.ResolvedObjectId == "brown");
        var hair = triples.First(t => t.Type == "HAS" && t.ResolvedObjectId.StartsWith("hair#")).ResolvedObjectId;
        Assert.All(triples.Where(t => t.Type == "HAS" && t.Subject == "Dustin" && t.Object == "hair"), t => Assert.Equal(hair, t.ResolvedObjectId));
        Assert.Contains(triples, t => t.Type == "DESCRIPTOR" && t.ResolvedSubjectId == hair && t.ResolvedObjectId == "long");
    }

    [Theory]
    [InlineData("THINK(NOT(IS))", "IS", "THINK,NOT")]
    [InlineData("QUESTION(CAN(MOVE))", "MOVE", "QUESTION,CAN")]
    [InlineData("FEEL(GOOD)", "FEEL(GOOD)", "")]
    [InlineData("NOT(FEEL(GOOD))", "FEEL(GOOD)", "NOT")]
    [InlineData("IF(NOT)", "IF(NOT)", "")]
    [InlineData("on(thing, surface)", "on(thing, surface)", "")]
    public void RelationTypes_SplitIntoOperatorsAndCore(string type, string core, string operators)
    {
        var parsed = RelationType.Parse(type);
        Assert.Equal(core, parsed.Core);
        Assert.Equal(operators, string.Join(",", parsed.Wrappers));
        Assert.Equal(type, parsed.ToString());
    }
}

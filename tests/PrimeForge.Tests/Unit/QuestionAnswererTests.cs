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

    // ------------------------------------------------------------------ wh-phrases: which dog, what color, how many

    [Fact]
    public async Task WhichAndWhatNoun_AskForMembersOfTheNamedKind()
    {
        var g = new TestGraph();
        await g.Say("Dustin has a dog named Rex. Dustin has a dog named Max. Dustin has a cat named Tom. Dogs are animals. Cats are animals. Rex is brown.");

        var dogs = await ExpectItems(g, "Which dog does Dustin have?", "Rex", "Max");
        Assert.DoesNotContain(dogs.Items, i => i.Name is "Tom" or "dog");
        Assert.Contains(dogs.Items.Single(i => i.Name == "Rex").Evidence, e => e.Line == "IS: {Rex, dog}" && e.Rule == "type");

        await ExpectItems(g, "What animal does Dustin have?", "Rex", "Max", "Tom");
        var brown = await ExpectItems(g, "Which animal is brown?", "Rex");
        Assert.Single(brown.Items);
        await Expect(g, "Which cat is brown?", Verdicts.Unknown);
    }

    [Fact]
    public async Task WhatKind_AnswersWithTheMostSpecificKind()
    {
        var g = new TestGraph();
        await g.Say("Poodles are dogs. Dogs are animals. Fifi is a poodle. Anna has Fifi.");

        // poodle, not dog or animal: a kind above another answer is less specific
        Assert.Equal("poodle", (await ExpectItems(g, "What animal is Fifi?", "poodle")).Text);
        Assert.Equal("poodle", (await ExpectItems(g, "What kind of animal is Fifi?", "poodle")).Text);

        // An individual answers "what kind of" with its kind below the asked one
        var kind = await ExpectItems(g, "What kind of dog does Anna have?", "poodle");
        Assert.Contains(kind.Evidence, e => e.Line == "HAS: {Anna, Fifi}");
        Assert.Contains(kind.Evidence, e => e.Line == "IS: {Fifi, poodle}");
    }

    [Fact]
    public async Task WhatColor_AsksForADescriptorOfThatDimension()
    {
        var g = new TestGraph();
        await g.Say("Dustin has brown hair. Rex is black. Dogs are friendly.");

        var hair = await ExpectItems(g, "What color is Dustin's hair?", "brown");
        Assert.Equal("brown", hair.Text);
        Assert.Contains(hair.Evidence, e => e.Line == "DESCRIPTOR: {hair, brown}");
        // That brown is a color is lexical knowledge, written when "brown" was read
        Assert.Contains(hair.Evidence, e => e.Line == "KIND: {brown, color}" && e.Sources.SequenceEqual(new[] { SemanticGraphService.LexiconSourceId }));
        Assert.Equal(g.Config.UserReliability * g.Config.SystemReliability, hair.Confidence, 6);

        Assert.Equal("black", (await ExpectItems(g, "What colour is Rex?", "black")).Text);
        // Friendly is no color, and nobody said what color dogs are
        await Expect(g, "What color are dogs?", Verdicts.Unknown);
    }

    [Fact]
    public async Task HowAdjective_AsksForTheValueOnThatScale()
    {
        var g = new TestGraph();
        await g.Say("Rex is very big. Elephants are huge. Dumbo is an elephant.");

        Assert.Equal("very big", (await ExpectItems(g, "How big is Rex?", "very big")).Text);
        // Inherited from the kind; huge rather than the "very big" read from it
        var dumbo = await ExpectItems(g, "How big is Dumbo?", "huge");
        Assert.Single(dumbo.Items);
        Assert.True(dumbo.Items[0].Inferred);
        await Expect(g, "How old is Rex?", Verdicts.Unknown);
    }

    [Fact]
    public async Task HowMany_CountsWhatMatches()
    {
        var g = new TestGraph();
        await g.Say("Dustin has two cats. Anna has a dog named Rex. Anna has a dog named Max. Anna has many friends.");

        var cats = await ExpectItems(g, "How many cats does Dustin have?", "cat");
        Assert.Equal(2, cats.Count);
        Assert.Equal("two", cats.Text);
        Assert.Contains(cats.Evidence, e => e.Line == "QUANTITY: {cat, two}" && e.Rule == "quantity");

        // Separate individuals add up, and each must hold
        var dogs = await ExpectItems(g, "How many dogs does Anna have?", "Rex", "Max");
        Assert.Equal(2, dogs.Count);
        Assert.Equal("two (Max, Rex)", dogs.Text);
        Assert.Equal(g.Config.UserReliability * g.Config.UserReliability, dogs.Confidence, 6);

        var friends = await ExpectItems(g, "How many friends does Anna have?", "friend");
        Assert.Null(friends.Count);
        Assert.Equal("many", friends.Text);
    }

    [Fact]
    public async Task HowMany_TakesAKindsNumberFromTheSentenceThatMatched()
    {
        var g = new TestGraph();
        await g.Say("Dogs have four legs. Spiders have eight legs. Rex is a dog. Dustin does not have a car.");

        // Both numbers are QUANTITY edges of leg: only the one asserted with "dogs have legs" counts for dogs
        Assert.Equal(4, (await g.Ask("How many legs do dogs have?")).Count);
        Assert.Equal(8, (await g.Ask("How many legs do spiders have?")).Count);
        var rex = await g.Ask("How many legs does Rex have?");
        Assert.Equal("four", rex.Text);
        Assert.True(rex.Items.Single().Inferred);

        var cars = await g.Ask("How many cars does Dustin have?");
        Assert.Equal(Verdicts.Answered, cars.Verdict);
        Assert.Equal(0, cars.Count);
        Assert.Equal("none", cars.Text);
        Assert.Contains(cars.Evidence, e => e.Polarity == "negative");
    }

    [Theory]
    [InlineData("What color is Dustin's hair?", "attr:(color/NN det:(What/DT))")]
    [InlineData("Which dog does Dustin have?", "dobj:(dog/NN det:(Which/DT))")]
    [InlineData("How many legs do dogs have?", "dobj:(legs/NNS det:(How/DT) det:(many/DT))")]
    [InlineData("Which animal is brown?", "nsubj:(animal/NN det:(Which/DT))")]
    [InlineData("What kind of animal is Rex?", "attr:(animal/NN det:(What/DT))")]
    [InlineData("How big is Rex?", "nsubj:(Rex/NNP) acomp:(big/JJ)")]
    [InlineData("What sound does a dog make?", "dobj:(sound/NN det:(What/DT))")]
    public void WhPhrases_ParseAsOneNounPhrase(string question, string expected)
    {
        var tree = new SyntaxParser(new Tokenizer()).ParseSentences(new Normalizer().Normalize(question)).Single();
        Assert.Contains(expected, tree.ToString());
    }

    [Fact]
    public void WhPhrases_IntroduceTheUnknown_AndHowManyIsNotMany()
    {
        var read = new TestGraph().Compile("How many cats does Dustin have?");
        StoryStorageAssert.Check(read, new[] { "QUESTION(HAS): {Dustin, cat}" }, new[] { "QUESTION(MANY(HAS)): {Dustin, cat}", "QUANTITY: {cat, many}" },
            "how many");
        var typing = read.Sentences.Single().Result.Triples.Single(t => t.Provenance.ScriptId == "referent");
        Assert.Equal("wh:how many", typing.Metadata["resolution"]);
        Assert.Equal("how many", read.Sentences.Single().RgTree.WhWord);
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

    [Fact]
    public async Task WeakClaims_DoNotOverrideStrongerEvidence_ForEvents()
    {
        var g = new TestGraph();
        await g.Say("Birds can fly. Penguins are birds. Penguins cannot fly. Pingu is a penguin.");
        // However often an LLM repeats itself, it does not outrank what a user said about penguins
        for (var i = 0; i < 3; i++) await g.Say("Pingu can fly.", sourceId: "model", role: "llm");

        var pingu = await Expect(g, "Can Pingu fly?", Verdicts.No);
        Assert.Equal("No: IS: {Pingu, penguin}; penguin cannot fly", pingu.Text);
        Assert.Equal(0.49, pingu.Confidence, 6);
        Assert.DoesNotContain(pingu.Evidence, e => e.Sources.Contains("model"));
        Assert.Contains(pingu.Context, e => e.Rule == "outweighed" && e.Polarity == "positive" && e.Sources.Contains("model"));
    }

    [Fact]
    public async Task WeakClaims_DoNotOverrideStrongerEvidence_ForRelations()
    {
        var g = new TestGraph();
        await g.Say("Dogs are friendly. Rex is a dog.");
        await g.Say("Rex is not friendly.", sourceId: "model", role: "llm");

        var friendly = await Expect(g, "Is Rex friendly?", Verdicts.Yes);
        Assert.Contains(friendly.Evidence, e => e.Line == "DESCRIPTOR: {dog, friendly}" && e.Rule == "inherited");
        Assert.Contains(friendly.Context, e => e.Rule == "outweighed" && e.Polarity == "negative" && e.Sources.Contains("model"));
    }

    [Fact]
    public async Task WeakClaims_DoNotOverrideStrongerEvidence_ForKinds()
    {
        var g = new TestGraph();
        await g.Say("Sundance is a dog.");
        await g.Say("Sundance is not a dog.", sourceId: "model", role: "llm");

        var dog = await Expect(g, "Is Sundance a dog?", Verdicts.Yes);
        Assert.Equal(g.Config.UserReliability, dog.Confidence, 6);
        Assert.Contains(dog.Context, e => e.Rule == "outweighed" && e.Polarity == "negative" && e.Sources.Contains("model"));
    }

    [Fact]
    public async Task StrongExceptions_StillOverrideTheirKind()
    {
        var g = new TestGraph();
        await g.Say("Birds can fly. Tweety is a bird. Tweety cannot fly.");

        var tweety = await Expect(g, "Can Tweety fly?", Verdicts.No);
        Assert.DoesNotContain(tweety.Context, e => e.Rule == "outweighed");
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

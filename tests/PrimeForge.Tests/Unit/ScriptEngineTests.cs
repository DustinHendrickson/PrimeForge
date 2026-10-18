using Xunit;

namespace PrimeForge.Tests.Unit;

[Trait("Category", "Unit")]
public class ScriptEngineTests
{
    [Fact]
    public void ReadmeExample_ProducesPrimeStoryStorage()
    {
        var read = new TestGraph().Compile("Dustin is human, he has brown hair.");

        StoryStorageAssert.Check(read, new[] { "IS: {Dustin, human}", "HAS: {Dustin, hair}", "DESCRIPTOR: {hair, brown}" },
            Array.Empty<string>(), "README example");
    }

    [Fact]
    public void Triples_CarryScopesProvenanceAndClock()
    {
        var read = new TestGraph().Compile("Dustin is human.");

        var triple = Assert.Single(read.Sentences[0].Result.Triples, t => t.Type == "IS");
        Assert.Equal("dustin", triple.ResolvedSubjectId);
        Assert.Equal("human", triple.ResolvedObjectId);
        Assert.Equal(EdgeScope.Instance, triple.SubjectScope);
        Assert.Equal(EdgeScope.Typical, triple.ObjectScope);
        Assert.Equal("is_noun_complement", triple.Provenance.ScriptId);
        Assert.Equal("is_noun_complement#0", triple.Provenance.RuleId);
        Assert.Equal(TestGraph.Start, triple.Provenance.Timestamp);
    }

    [Fact]
    public void Referents_CarryAcrossSentences()
    {
        var read = new TestGraph().Compile("Dustin has a dog. The dog is brown. It barks.");
        var triples = read.Sentences.SelectMany(s => s.Result.Triples).ToList();

        var dogId = triples.Single(t => t.Type == "HAS").ResolvedObjectId;
        Assert.StartsWith("dog#ex.", dogId);
        Assert.Contains(triples, t => t.Type == "IS" && t.ResolvedSubjectId == dogId && t.ResolvedObjectId == "dog");
        Assert.Contains(triples, t => t.Type == "DESCRIPTOR" && t.ResolvedSubjectId == dogId && t.ResolvedObjectId == "brown");
        Assert.Contains(triples, t => t.Type == "BARK" && t.ResolvedSubjectId == dogId);
    }

    [Fact]
    public void Pronouns_ResolveToTheRightAntecedent()
    {
        var read = new TestGraph().Compile("Dustin has a dog. He likes it.");
        var feel = read.Sentences[1].Result.Triples.Single(t => t.Type == "FEEL(GOOD)");

        Assert.Equal("dustin", feel.ResolvedSubjectId);
        Assert.StartsWith("dog#", feel.ResolvedObjectId);
    }

    [Fact]
    public void Pronouns_PreferRecentSubjects()
    {
        var read = new TestGraph().Compile("The dog chased a cat into the garden because it was angry.");
        var angry = read.Sentences[0].Result.Triples.Single(t => t.Type == "DESCRIPTOR" && t.ResolvedObjectId == "angry");

        Assert.StartsWith("dog#", angry.ResolvedSubjectId);
    }

    [Fact]
    public void Pronouns_RespectFormsTheTextAlreadyUsed()
    {
        // Anna was called "she", so "him" must be Rex
        var read = new TestGraph().Compile("Anna has a dog named Rex. She walks every day. The cats love him.");
        var love = read.Sentences[2].Result.Triples.Single(t => t.Type == "VERY(FEEL(GOOD))");

        Assert.Equal("rex", love.ResolvedObjectId);
    }

    [Fact]
    public void Pronouns_AgreeWithGenderEstablishedByANoun()
    {
        // No pronoun has been used for Anna yet: "sister" in the RG Tree establishes her gender, so "him" is Rex
        var read = new TestGraph().Compile("My sister Anna has a dog named Rex. The cats love him.");
        var love = read.Sentences[1].Result.Triples.Single(t => t.Type == "VERY(FEEL(GOOD))");

        Assert.Equal("rex", love.ResolvedObjectId);
    }

    [Fact]
    public void Names_NeverDecideGender()
    {
        // Nothing in the text establishes a gender for either name, so the most salient subject wins
        var read = new TestGraph().Compile("Anna met Rex. He smiled.");
        var smile = read.Sentences[1].Result.Triples.Single(t => t.Type == "SMILE");

        Assert.Equal("anna", smile.ResolvedSubjectId);
    }

    [Fact]
    public void DirectSpeech_ShiftsIToTheQuotedSpeaker()
    {
        var read = new TestGraph().Compile("I am tired, said the boy.");
        var tired = read.Sentences[0].Result.Triples.Single(t => t.Type == "SAY(DESCRIPTOR)");

        Assert.StartsWith("boy#", tired.ResolvedSubjectId);
    }

    [Fact]
    public void SpeakerAndAddressee_ComeFromTheDiscourse()
    {
        var graph = new TestGraph();
        var read = graph.Reading.Compile("I have a dog. You have a cat.", new DiscourseContext("c1", speakerId: "user:dustin", addresseeId: "llm:claude"));
        var triples = read.Sentences.SelectMany(s => s.Result.Triples).ToList();

        Assert.Contains(triples, t => t.Type == "HAS" && t.ResolvedSubjectId == "user:dustin");
        Assert.Contains(triples, t => t.Type == "HAS" && t.ResolvedSubjectId == "llm:claude");
    }

    [Fact]
    public void GenericStatements_AreAboutKinds_EpisodicOnesAboutIndividuals()
    {
        var read = new TestGraph().Compile("Dogs bark. A dog barked.");

        Assert.Contains(read.Sentences[0].Result.Triples, t => t.Type == "BARK" && t.ResolvedSubjectId == "dog" && t.SubjectScope == EdgeScope.Typical);
        Assert.Contains(read.Sentences[1].Result.Triples, t => t.Type == "BARK" && t.ResolvedSubjectId.StartsWith("dog#") && t.SubjectScope == EdgeScope.Instance);
    }

    [Fact]
    public void NoMatchingScript_ProducesOnlyTheStory()
    {
        var read = new TestGraph().Compile("Hello.");

        Assert.DoesNotContain(read.Sentences.SelectMany(s => s.Result.Triples), t => !t.IsStoryEdge && t.Type != "IS");
    }

    [Fact]
    public void Compilation_IsDeterministic()
    {
        const string text = "Dustin thinks that Sundance is a very big dog. If it rains, Sundance stays inside the house.";
        var first = new TestGraph().Compile(text).StoryStorage.ToList();
        var second = new TestGraph().Compile(text).StoryStorage.ToList();

        Assert.Equal(first, second);
    }
}

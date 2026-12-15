using Xunit;

namespace PrimeForge.Tests.Unit;

[Trait("Category", "Unit")]
public class SyntaxParserTests
{
    private static readonly SyntaxParser Parser = new(new Tokenizer());

    private static string Parse(string sentence) => Parser.Parse(new Normalizer().Normalize(sentence)).ToString();

    [Theory]
    [InlineData("Dustin is human.", "(is/VBZ nsubj:(Dustin/NNP) attr:(human/NN))")]
    [InlineData("Is Sundance a dog?", "(Is/VBZ nsubj:(Sundance/NNP) attr:(dog/NN det:(a/DT)))")]
    [InlineData("Dustin thinks Sundance is a dog.", "(thinks/VBZ nsubj:(Dustin/NNP) ccomp:(is/VBZ nsubj:(Sundance/NNP) attr:(dog/NN det:(a/DT))))")]
    [InlineData("Dustin's dog is very big.", "(is/VBZ nsubj:(dog/NN poss:(Dustin/NNP)) acomp:(big/JJ advmod:(very/RB)))")]
    [InlineData("Sundance is not a cat.", "(is/VBZ neg:(not/NEG) nsubj:(Sundance/NNP) attr:(cat/NN det:(a/DT)))")]
    public void Parses_CoreConstructions(string sentence, string expected)
    {
        Assert.Equal(expected, Parse(sentence));
    }

    [Fact]
    public void RelativeClause_AttachesToItsNoun_WithTheNounAsSubject()
    {
        var tree = Parser.Parse("The dog that barked is brown.");

        var subject = tree.ChildWith("nsubj")!;
        var relative = subject.ChildWith("relcl")!;
        Assert.Equal("barked", relative.Label);
        Assert.Equal(subject.NodeId, relative.ChildWith("nsubj")!.NodeId);
        Assert.Equal("brown", tree.ChildWith("acomp")!.Label);
    }

    [Theory]
    [InlineData("She runs.", "she", "feminine")]
    [InlineData("He runs.", "he", "masculine")]
    [InlineData("It runs.", "it", "neuter")]
    [InlineData("The boy runs.", "boy", "masculine")]
    [InlineData("My sister Anna runs.", "Anna", "feminine")]
    [InlineData("Anna runs.", "Anna", null)]
    public void RgTree_CarriesGenderFromTheWordsNotFromNames(string sentence, string lemma, string? gender)
    {
        var rg = new RgTreeBuilder().Build(Parser.Parse(sentence));

        var subject = Assert.Single(rg.Subjects);
        Assert.Equal(lemma, subject.Lemma);
        Assert.Equal(gender, subject.Gender);
    }

    [Fact]
    public void SplitsSentences_AndRecordsMood()
    {
        var trees = Parser.ParseSentences("Sundance barks. Does Sundance bark? Sit.");

        Assert.Equal(new[] { "declarative", "interrogative", "imperative" }, trees.Select(t => t.Feature("mood")));
    }

    [Theory]
    [InlineData("don't", new[] { "do", "n't" })]
    [InlineData("Dustin's", new[] { "Dustin", "'s" })]
    [InlineData("can't", new[] { "can", "n't" })]
    [InlineData("next to the park", new[] { "next_to", "the", "park" })]
    public void Tokenizer_SplitsContractions_AndJoinsMultiWordPrepositions(string text, string[] expected)
    {
        Assert.Equal(expected, new Tokenizer().Tokenize(text));
    }

    [Theory]
    [InlineData("What color is Dustin's hair?", "What color is Dustin's hair?")]
    [InlineData("Pingu can't fly, can he?", "Pingu can't fly, can he?")]
    [InlineData("I won't go. Can't you?", "I won't go. Can't you?")]
    [InlineData("Rex isn't next to the car (yet).", "Rex isn't next to the car (yet).")]
    [InlineData("Pingu cannot fly.", "Pingu can't fly.")]
    public void Detokenize_GivesTheSentenceBackAsWritten(string text, string expected)
    {
        Assert.Equal(expected, Tokenizer.Detokenize(new Tokenizer().Tokenize(text)));
    }

    [Fact]
    public void SentenceText_IsReadable()
    {
        Assert.Equal("What color is Dustin's hair?", Parser.Parse("What color is Dustin's hair?").Feature("text"));
    }

    [Fact]
    public void VerbFeatures_CaptureTenseAspectVoiceAndModality()
    {
        var progressive = Parser.Parse("Sundance is running.");
        var passive = Parser.Parse("The ball was kicked by Dustin.");
        var modal = Parser.Parse("Sundance might swim.");

        Assert.Equal("progressive", progressive.Feature("aspect"));
        Assert.Equal("passive", passive.Feature("voice"));
        Assert.Equal("past", passive.Feature("tense"));
        Assert.Equal("MAYBE", modal.Feature("modalPrime"));
    }
}

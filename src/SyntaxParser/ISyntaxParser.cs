namespace PrimeForge;

public interface ISyntaxParser
{
    /// <summary>Parses the first sentence of the input.</summary>
    SyntaxTreeNode Parse(string sentence);

    /// <summary>Splits text into sentences and parses each into a clause tree rooted at its main verb.</summary>
    List<SyntaxTreeNode> ParseSentences(string text);
}

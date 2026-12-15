using System.Text.RegularExpressions;

namespace PrimeForge;

public class Normalizer : INormalizer
{
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    public string Normalize(string input)
    {
        // Case is preserved: capitalization is how proper nouns (Instances) are recognised downstream
        var text = input
            .Replace('’', '\'').Replace('‘', '\'')
            .Replace('“', '"').Replace('”', '"')
            .Replace('—', ',').Replace('–', '-');
        return Whitespace.Replace(text, " ").Trim();
    }
}

public interface INormalizer
{
    string Normalize(string input);
}

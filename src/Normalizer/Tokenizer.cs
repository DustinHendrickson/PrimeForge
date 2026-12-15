using System.Text.RegularExpressions;

namespace PrimeForge;

/// <summary>
/// Splits normalized text into tokens: words, numbers and punctuation. Contractions are split into their
/// parts (don't → do n't, I'm → I 'm, Dustin's → Dustin 's) and multi-word prepositions are joined
/// with '_' (next to → next_to) so the parser sees them as one word.
/// </summary>
public class Tokenizer : ITokenizer
{
    private static readonly Regex TokenPattern = new(@"[A-Za-z0-9]+(?:[-'][A-Za-z0-9]+)*'?|[.,!?;:""()]", RegexOptions.Compiled);

    private static readonly Dictionary<string, string[]> IrregularContractions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["can't"] = new[] { "can", "n't" },
        ["cannot"] = new[] { "can", "n't" },
        ["won't"] = new[] { "will", "n't" },
        ["shan't"] = new[] { "shall", "n't" },
        ["ain't"] = new[] { "is", "n't" },
        ["let's"] = new[] { "let", "us" }
    };

    private static readonly string[] Clitics = { "n't", "'s", "'m", "'re", "'ve", "'ll", "'d" };

    /// <summary>Contractions whose first part was respelled when split (can't → can n't): put back as written.</summary>
    private static readonly Dictionary<string, string> Rejoined = new(StringComparer.OrdinalIgnoreCase)
    {
        ["can"] = "can't", ["will"] = "won't", ["shall"] = "shan't"
    };

    /// <summary>
    /// Tokens back to readable text, for sentence text shown to people and kept as provenance: clitics and punctuation
    /// rejoin their word ("Dustin 's hair ?" → "Dustin's hair?"), joined prepositions get their space back.
    /// </summary>
    public static string Detokenize(IEnumerable<string> tokens)
    {
        var text = new System.Text.StringBuilder();
        var lastWord = "";
        var openBracket = false;
        foreach (var token in tokens)
        {
            if (token.Equals("n't", StringComparison.OrdinalIgnoreCase) && Rejoined.TryGetValue(lastWord, out var whole))
            {
                // Replace the stem with the whole contraction, keeping its capital ("Won't")
                text.Length -= lastWord.Length;
                text.Append(char.IsUpper(lastWord[0]) ? char.ToUpperInvariant(whole[0]) + whole[1..] : whole);
                lastWord = whole;
                continue;
            }
            var attachLeft = token is "." or "," or "!" or "?" or ";" or ":" or ")"
                || Clitics.Contains(token, StringComparer.OrdinalIgnoreCase);
            if (text.Length > 0 && !attachLeft && !openBracket) text.Append(' ');
            text.Append(token.Replace('_', ' '));
            openBracket = token == "(";
            lastWord = token;
        }
        return text.ToString();
    }

    public List<string> Tokenize(string input)
    {
        var raw = new List<string>();
        foreach (Match match in TokenPattern.Matches(input))
        {
            raw.AddRange(SplitContraction(match.Value));
        }
        return JoinMultiWordPrepositions(raw);
    }

    private static IEnumerable<string> SplitContraction(string word)
    {
        // "Can't you?" keeps its capital: Can n't
        if (IrregularContractions.TryGetValue(word, out var parts))
            return char.IsUpper(word[0]) ? parts.Select((p, i) => i == 0 ? char.ToUpperInvariant(p[0]) + p[1..] : p) : parts;

        foreach (var clitic in Clitics)
        {
            if (word.Length > clitic.Length && word.EndsWith(clitic, StringComparison.OrdinalIgnoreCase))
            {
                return new[] { word[..^clitic.Length], clitic.ToLowerInvariant() };
            }
        }
        // Plural possessive: dogs' → dogs 's
        if (word.EndsWith('\'') && word.Length > 1) return new[] { word[..^1], "'s" };
        return new[] { word };
    }

    private static List<string> JoinMultiWordPrepositions(List<string> tokens)
    {
        var result = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var matched = Lexicon.MultiWordPrepositions
                .Where(p => i + p.Length <= tokens.Count
                    && p.Select((w, k) => string.Equals(tokens[i + k], w, StringComparison.OrdinalIgnoreCase)).All(x => x))
                .OrderByDescending(p => p.Length)
                .FirstOrDefault();
            if (matched != null)
            {
                result.Add(string.Join('_', matched));
                i += matched.Length - 1;
            }
            else
            {
                result.Add(tokens[i]);
            }
        }
        return result;
    }
}

public interface ITokenizer
{
    List<string> Tokenize(string input);
}

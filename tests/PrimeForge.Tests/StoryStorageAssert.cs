using System.Text.RegularExpressions;

namespace PrimeForge.Tests;

/// <summary>Matches Prime Story Storage lines ("TYPE: {Subject, Object}"), case-insensitively, with "*" as a name wildcard.</summary>
public static class StoryStorageAssert
{
    private static readonly Regex LinePattern = new(@"^(?<type>.+): \{(?<from>.*), (?<to>.*)\}$", RegexOptions.Compiled);

    public static bool Contains(IEnumerable<string> lines, string expected)
    {
        var e = LinePattern.Match(expected);
        if (!e.Success) throw new ArgumentException($"Not a Prime Story Storage line: {expected}");
        return lines.Any(line =>
        {
            var l = LinePattern.Match(line);
            return l.Success
                && string.Equals(l.Groups["type"].Value, e.Groups["type"].Value, StringComparison.OrdinalIgnoreCase)
                && NameMatches(l.Groups["from"].Value, e.Groups["from"].Value)
                && NameMatches(l.Groups["to"].Value, e.Groups["to"].Value);
        });
    }

    public static void Check(ReadResult read, IEnumerable<string> expect, IEnumerable<string> reject, string label)
    {
        var lines = read.StoryStorage.ToList();
        var missing = expect.Where(x => !Contains(lines, x)).ToList();
        var unwanted = reject.Where(x => Contains(lines, x)).ToList();
        if (missing.Count == 0 && unwanted.Count == 0) return;

        var report = $"{label}\n"
            + (missing.Count > 0 ? $"  missing:  {string.Join(" | ", missing)}\n" : "")
            + (unwanted.Count > 0 ? $"  rejected but present: {string.Join(" | ", unwanted)}\n" : "")
            + string.Join("\n", read.Sentences.Select(s => $"  syntax:   {s.SyntaxTree}"))
            + "\n  produced:\n    " + string.Join("\n    ", lines);
        throw new Xunit.Sdk.XunitException(report);
    }

    private static bool NameMatches(string actual, string expected) =>
        expected == "*" || string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
}

using System.Text.RegularExpressions;

namespace PrimeForge;

/// <summary>
/// When a state held, as the sentence tells it (valid time). When it was written down is EdgeSource.Timestamp (transaction
/// time); the two are independent. It lives on the assertion, not on the edge: two sentences may date one fact differently.
/// Null (every fact stored before this existed, and plain present tense) means "so when it was said".
/// </summary>
public class FactTime
{
    /// <summary>It was so at some time before it was said ("Dustin had a car"); nothing is said about now.</summary>
    public const string Past = "past";

    /// <summary>It will be so ("Rex will be big").</summary>
    public const string Future = "future";

    /// <summary>An event made it so ("Dustin sold the car" → he does not have it since). Replaces what was said before.</summary>
    public const string Since = "since";

    /// <summary>It was so up to an event ("Dustin sold the car" → he had it until then).</summary>
    public const string Until = "until";

    /// <summary>Read off a noun phrase that only identifies something ("Dustin's car", "the big dog"): no time is claimed.</summary>
    public const string Undated = "undated";

    public string Relation { get; set; } = Undated;

    /// <summary>The time words used: yesterday, last week, 3 days ago.</summary>
    public string? Key { get; set; }

    /// <summary>What the time words come to, from the moment of speaking (UTC days): from inclusive, to exclusive.</summary>
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }

    /// <summary>The story (event) that started or ended the state.</summary>
    public string? EventId { get; set; }

    public override string ToString()
    {
        var day = From == null ? string.Empty
            : To is { } to && to > From.Value.AddDays(1) ? $" ({From:yyyy-MM-dd} to {to.AddDays(-1):yyyy-MM-dd})" : $" ({From:yyyy-MM-dd})";
        return Relation + (Key != null ? $" {Key}{day}" : string.Empty);
    }

    /// <summary>
    /// The days a time expression names, counted from the moment of speaking; null when it names none ("recently", "once").
    /// Weeks start on Monday. Days are UTC days, since a sentence carries no time zone.
    /// </summary>
    public static (DateTime From, DateTime To)? Resolve(string? key, DateTime spokenAt)
    {
        if (key == null) return null;
        var today = DateTime.SpecifyKind(spokenAt.Date, DateTimeKind.Utc);
        var week = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var year = new DateTime(today.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        switch (key)
        {
            case "today": return (today, today.AddDays(1));
            case "yesterday": return (today.AddDays(-1), today);
            case "tomorrow": return (today.AddDays(1), today.AddDays(2));
            case "last week": return (week.AddDays(-7), week);
            case "next week": return (week.AddDays(7), week.AddDays(14));
            case "last month": return (month.AddMonths(-1), month);
            case "next month": return (month.AddMonths(1), month.AddMonths(2));
            case "last year": return (year.AddYears(-1), year);
            case "next year": return (year.AddYears(1), year.AddYears(2));
        }
        var ago = Regex.Match(key, @"^(?<n>\w+) (?<unit>day|week|month|year)s? ago$");
        if (!ago.Success) return null;
        var word = ago.Groups["n"].Value;
        var n = word is "a" or "an" ? 1 : Lexicon.Numbers.TryGetValue(word, out var number) ? number : int.TryParse(word, out var digits) ? digits : -1;
        if (n is < 0 or > 5000) return null;
        // "Three years ago" is no exact day: the unit counted in is as precise as it gets
        return ago.Groups["unit"].Value switch
        {
            "day" => (today.AddDays(-n), today.AddDays(1 - n)),
            "week" => (week.AddDays(-7 * n), week.AddDays(7 - 7 * n)),
            "month" => (month.AddMonths(-n), month.AddMonths(1 - n)),
            _ => n < year.Year ? (year.AddYears(-n), year.AddYears(1 - n)) : null
        };
    }
}

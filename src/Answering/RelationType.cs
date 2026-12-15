namespace PrimeForge;

/// <summary>
/// A stored relation type split into the operators wrapping it (outermost first) and its core relation:
/// THINK(NOT(IS)) → [THINK, NOT] + IS; QUESTION(CAN(MOVE)) → [QUESTION, CAN] + MOVE. Relations whose own name
/// has parentheses (FEEL(GOOD), on(thing, surface), MORE(big), IF(NOT)) stay whole.
/// </summary>
public sealed class RelationType
{
    /// <summary>Operator primes that Prime Scripts wrap around relations.</summary>
    public static readonly IReadOnlySet<string> Operators = new HashSet<string>(StringComparer.Ordinal)
    {
        "QUESTION", "NOT", "MAYBE", "CAN", "IF", "THINK", "SAY", "WANT", "DONT_WANT", "VERY",
        "SOME", "ALL", "MANY", "FEW", "MUCH", "LITTLE"
    };

    public RelationType(IReadOnlyList<string> wrappers, string core)
    {
        Wrappers = wrappers;
        Core = core;
    }

    public IReadOnlyList<string> Wrappers { get; }
    public string Core { get; }

    public static RelationType Parse(string type)
    {
        var wrappers = new List<string>();
        var rest = type;
        while (true)
        {
            var open = rest.IndexOf('(');
            if (open <= 0 || !rest.EndsWith(')')) break;
            var head = rest[..open];
            var inner = rest[(open + 1)..^1];
            // IF(NOT) is a relation of its own, not IF wrapped around nothing
            if (!Operators.Contains(head) || inner.Length == 0 || Operators.Contains(inner)) break;
            wrappers.Add(head);
            rest = inner;
        }
        return new RelationType(wrappers, rest);
    }

    public override string ToString() => Compose(Wrappers, Core);

    /// <summary>The claim that denies this one: HAS ↔ NOT(HAS), CAN(MOVE) ↔ NOT(CAN(MOVE)), ALL(HAS) ↔ NOT(ALL(HAS)).</summary>
    public static string Opposite(string type) =>
        type.StartsWith("NOT(", StringComparison.Ordinal) && type.EndsWith(')') ? type[4..^1] : $"NOT({type})";

    public static string Compose(IEnumerable<string> wrappers, string core)
    {
        var list = wrappers.ToList();
        for (var i = list.Count - 1; i >= 0; i--) core = $"{list[i]}({core})";
        return core;
    }
}

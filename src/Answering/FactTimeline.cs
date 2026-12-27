namespace PrimeForge;

/// <summary>What time a question is about.</summary>
public enum LensKind { Any, Present, Past, Future }

/// <param name="From">The stated time asked about ("Was Rex big yesterday?"), when there is one.</param>
public sealed record TimeLens(LensKind Kind, DateTime? From = null, DateTime? To = null)
{
    public static readonly TimeLens Any = new(LensKind.Any);
    public static readonly TimeLens Present = new(LensKind.Present);

    /// <summary>The time a fact read from a question or claim is about: its tense, or none for a phrase that only identifies.</summary>
    public static TimeLens Of(FactTime? when) => when?.Relation switch
    {
        null => Present,
        FactTime.Past => new TimeLens(LensKind.Past, when.From, when.To),
        FactTime.Future => new TimeLens(LensKind.Future),
        _ => Any
    };
}

/// <summary>
/// Reads the assertions behind an edge as a history. Nothing is ever deleted or rewritten: a later change makes an earlier
/// assertion stop counting for the present, and it goes on counting for the past.
///   - A change ("sold", "bought", "no longer") replaces what was said before it about the same two things, for now.
///   - Two plain statements that disagree are a disagreement, not a change: both count, and the answer is "conflicting".
///   - So is a plain statement made after a change ("Dustin has the car", said after he sold it).
///   - A weak source's change (an LLM's, or one a reviewer overruled) does not replace a stronger source's statement.
/// Only states have a history. An event ("Dustin sold the car") happened, and goes on having happened.
/// </summary>
public static class FactTimeline
{
    private static readonly HashSet<string> States = new(StringComparer.Ordinal)
    {
        "HAS", "IS", "DESCRIPTOR", "BE_SOMEWHERE", "INSIDE", "ABOVE", "BELOW", "NEAR", "FAR", "SIDE", "on(thing, surface)",
        "FEEL(GOOD)", "FEEL(BAD)",
        // Named like operators, so a denied one parses whole
        "KNOW", "THINK", "NOT(THINK)"
    };

    public static bool IsState(string core) => States.Contains(core);

    /// <summary>Whether the edge says anything about the time asked about.</summary>
    /// <param name="edges">Edges to look for changes in; those between the same two things are used.</param>
    /// <param name="weak">Edges too poorly supported to replace anything.</param>
    public static bool Bears(SemanticEdge edge, IEnumerable<SemanticEdge> edges, TimeLens lens, Func<SemanticEdge, bool> weak)
    {
        var type = RelationType.Parse(edge.Type);
        if (!IsState(type.Core) || edge.Sources.Count == 0) return true;
        var denied = type.Wrappers.Contains("NOT");
        // What is said of a kind ("Penguins are not mammals") is no more about today than about last week
        var generic = edge.Scope == EdgeScope.Typical;
        bool Has(Func<string?, bool> relation) => edge.Sources.Any(s => relation(s.Provenance?.When?.Relation));

        switch (lens.Kind)
        {
            case LensKind.Any:
                return Has(r => r != FactTime.Future && !(denied && r == FactTime.Since));
            case LensKind.Future:
                return Has(r => r == FactTime.Future || generic && r == null);
            case LensKind.Past when lens.From is { } from && lens.To is { } to:
                return edge.Sources.Any(s => HeldDuring(s, from, to, generic));
            case LensKind.Past:
                // That it is not so now says nothing about before; that it is so was already true when it was said
                return Has(r => r == FactTime.Past || r != FactTime.Future && (!denied || generic && r == null));
            default:
                var changes = Changes(edge, type, edges, weak);
                return edge.Sources.Any(s => s.Provenance?.When?.Relation is null or FactTime.Since or FactTime.Undated && !Replaced(s, changes));
        }
    }

    /// <summary>How an edge that is not so now is described; null when it is.</summary>
    public static string? Describe(SemanticEdge edge, IEnumerable<SemanticEdge> edges, Func<SemanticEdge, bool> weak)
    {
        var type = RelationType.Parse(edge.Type);
        if (!IsState(type.Core)) return null;
        if (Bears(edge, edges, TimeLens.Present, weak))
        {
            // "since" is worth saying only when the change is what stands
            var since = edge.Sources.LastOrDefault(s => s.Provenance?.When?.Relation == FactTime.Since);
            return since == null ? null : $"since: \"{since.RawText.Trim()}\"{Dated(since)}";
        }
        var change = Changes(edge, type, edges, weak).OrderBy(Order).LastOrDefault();
        if (change != null) return $"until: \"{change.RawText.Trim()}\"{Dated(change)}";
        var last = edge.Sources.OrderBy(Order).Last();
        return last.Provenance?.When?.Relation == FactTime.Future ? $"expected{Dated(last)}" : $"in the past{Dated(last)}";
    }

    private static string Dated(EdgeSource source)
    {
        var when = source.Provenance?.When;
        if (when?.Key == null) return string.Empty;
        return when.From is { } from ? $", {when.Key} ({from:yyyy-MM-dd})" : $", {when.Key}";
    }

    private static bool HeldDuring(EdgeSource source, DateTime from, DateTime to, bool generic)
    {
        var when = source.Provenance?.When;
        return when?.Relation switch
        {
            null => generic || source.Timestamp >= from && source.Timestamp < to,
            FactTime.Past => when.From is { } start && when.To is { } end && start < to && end > from,
            // Started before the time asked about, as far as that is known
            FactTime.Since => (when.To ?? source.Timestamp) <= from,
            _ => false
        };
    }

    /// <summary>Changes that bear on this edge: "since" assertions of the plain or denied form of the same relation.</summary>
    private static List<EdgeSource> Changes(SemanticEdge edge, RelationType type, IEnumerable<SemanticEdge> edges, Func<SemanticEdge, bool> weak) => edges
        .Where(e => e.FromNodeId == edge.FromNodeId && e.ToNodeId == edge.ToNodeId && e.Type != edge.Type)
        .Where(e => RelationType.Parse(e.Type) is var other && other.Core == type.Core && other.Wrappers.All(w => w == "NOT"))
        .Where(e => !weak(e) || weak(edge))
        .SelectMany(e => e.Sources)
        .Where(s => s.Provenance?.When?.Relation == FactTime.Since)
        .ToList();

    private static bool Replaced(EdgeSource source, List<EdgeSource> changes) =>
        // "Dustin's old car" after he sold it still names the car; it does not say he has it back
        changes.Any(c => source.Provenance?.When?.Relation == FactTime.Undated || Order(c).CompareTo(Order(source)) >= 0);

    /// <summary>
    /// The order things were said in: by the clock, then by place in the text (one text is read in one instant).
    /// A sentence's own change comes after its presuppositions ("Dustin sold his car").
    /// </summary>
    private static (DateTime At, int Sentence) Order(EdgeSource source)
    {
        var id = source.Provenance?.SentenceId ?? string.Empty;
        var dot = id.LastIndexOf(".s", StringComparison.Ordinal);
        return (source.Timestamp, dot >= 0 && int.TryParse(id[(dot + 2)..], out var n) ? n : 0);
    }
}

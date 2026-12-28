namespace PrimeForge;

/// <summary>What time a question is about.</summary>
public enum LensKind { Any, Present, Past, Future }

/// <param name="From">The stated time asked about ("Was Rex big yesterday?"), when there is one.</param>
/// <param name="Living">Asked where someone lives, which a visit elsewhere does not change.</param>
/// <param name="Earlier">Asked what was so before what is so now ("Where was John before?").</param>
/// <param name="Latest">Of the places someone was before, only the last one.</param>
public sealed record TimeLens(LensKind Kind, DateTime? From = null, DateTime? To = null, bool Living = false, bool Earlier = false, bool Latest = false)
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

/// <summary>What it takes to see whether a fact about something still stands: the other facts about it, and which places lie in which.</summary>
public sealed class FactHistory
{
    private const int MostContainers = 50;

    public IReadOnlyList<SemanticEdge> Edges { get; private init; } = Array.Empty<SemanticEdge>();

    /// <summary>For each place the thing was said to be at: that place and those it is known to be in.</summary>
    private Dictionary<string, HashSet<string>> Within { get; init; } = new(StringComparer.Ordinal);

    public static async Task<FactHistory> LoadAsync(string nodeId, Func<string, Task<IReadOnlyList<SemanticEdge>>> edgesOf)
    {
        var history = new FactHistory { Edges = await edgesOf(nodeId) };
        var places = history.Edges.Where(e => e.FromNodeId == nodeId && FactTimeline.IsPlace(RelationType.Parse(e.Type).Core)).ToList();
        if (!places.Any(e => e.Sources.Any(s => s.Provenance?.When?.Relation == FactTime.Since))) return history;
        foreach (var place in places.Select(e => e.ToNodeId).Distinct())
        {
            var found = history.Within[place] = new HashSet<string>(StringComparer.Ordinal) { place };
            var queue = new Queue<string>(new[] { place });
            while (queue.Count > 0 && found.Count < MostContainers)
            {
                var next = queue.Dequeue();
                foreach (var edge in (await edgesOf(next)).Where(e => e.FromNodeId == next && e.Type == "INSIDE"))
                    if (found.Add(edge.ToNodeId)) queue.Enqueue(edge.ToNodeId);
            }
        }
        return history;
    }

    public bool IsWithin(string place, string container) => place == container || Within.TryGetValue(place, out var containers) && containers.Contains(container);
}

/// <summary>
/// Reads the assertions behind an edge as a history. Nothing is ever deleted or rewritten: a later change makes an earlier
/// assertion stop counting for the present, and it goes on counting for the past.
///   - A change ("sold", "bought", "no longer") replaces what was said before it about the same two things, for now.
///   - Two plain statements that disagree are a disagreement, not a change: both count, and the answer is "conflicting".
///   - So is a plain statement made after a change ("Dustin has the car", said after he sold it).
///   - A weak source's change (an LLM's, or one a reviewer overruled) does not replace a stronger source's statement.
///   - Nothing is in two places: a move ("went to Texas") replaces where it was said to be before, unless one place is known
///     to lie in the other. Two plain statements of place both stand, since either may lie in the other for all we know.
///   - Where someone lives is changed by moving house, not by going somewhere.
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

    /// <summary>Relations that say where something is.</summary>
    private static readonly HashSet<string> Places = new(StringComparer.Ordinal)
        { "BE_SOMEWHERE", "INSIDE", "ABOVE", "BELOW", "NEAR", "FAR", "SIDE", "on(thing, surface)" };

    /// <summary>The molecule for moving house: the one move that changes where someone lives.</summary>
    public const string Relocation = "molecule:RELOCATE";

    public static bool IsState(string core) => States.Contains(core);

    public static bool IsPlace(string core) => Places.Contains(core);

    /// <summary>Whether the edge says anything about the time asked about.</summary>
    /// <param name="history">What else is known of the thing the edge starts from.</param>
    /// <param name="weak">Edges too poorly supported to replace anything.</param>
    public static bool Bears(SemanticEdge edge, FactHistory history, TimeLens lens, Func<SemanticEdge, bool> weak)
    {
        var type = RelationType.Parse(edge.Type);
        if (!IsState(type.Core) || edge.Sources.Count == 0) return true;
        var denied = type.Wrappers.Contains("NOT");
        // What is said of a kind ("Penguins are not mammals") is no more about today than about last week
        var generic = edge.Scope == EdgeScope.Typical;
        var sources = Counted(edge, type, history, lens);
        bool Has(Func<string?, bool> relation) => sources.Any(s => relation(s.Provenance?.When?.Relation));

        switch (lens.Kind)
        {
            case LensKind.Any when !lens.Earlier:
                return Has(r => r != FactTime.Future && !(denied && r == FactTime.Since));
            case LensKind.Future:
                return Has(r => r == FactTime.Future || generic && r == null);
            case not LensKind.Future when lens.Earlier:
                return !denied && Has(r => r != FactTime.Future) && !Bears(edge, history, TimeLens.Present with { Living = lens.Living }, weak)
                    && !(lens.Latest && IsPlace(type.Core) && LeftLater(edge, sources, history, lens, weak));
            case LensKind.Past when lens.From is { } from && lens.To is { } to:
                var ended = Changes(edge, type, history, lens.Living, weak);
                return sources.Any(s => HeldDuring(s, from, to, generic, ended));
            case LensKind.Past:
                // That it is not so now says nothing about before; that it is so was already true when it was said
                return Has(r => r == FactTime.Past || r != FactTime.Future && (!denied || generic && r == null));
            default:
                var changes = Changes(edge, type, history, lens.Living, weak);
                return sources.Any(s => s.Provenance?.When?.Relation is null or FactTime.Since or FactTime.Undated && !Replaced(s, changes));
        }
    }

    /// <summary>How an edge that is not so now is described; null when it is.</summary>
    public static string? Describe(SemanticEdge edge, FactHistory history, Func<SemanticEdge, bool> weak, bool living = false)
    {
        var type = RelationType.Parse(edge.Type);
        if (!IsState(type.Core)) return null;
        if (Bears(edge, history, TimeLens.Present with { Living = living }, weak))
        {
            // "since" is worth saying only when the change is what stands
            var since = edge.Sources.LastOrDefault(s => s.Provenance?.When?.Relation == FactTime.Since);
            return since == null ? null : $"since: \"{since.RawText.Trim()}\"{Dated(since)}";
        }
        var change = Ending(edge, history, living, weak);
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

    /// <summary>The assertion that ended the state for good, if one did: the last change, or the event it is said to have lasted until.</summary>
    public static EdgeSource? Ending(SemanticEdge edge, FactHistory history, bool living, Func<SemanticEdge, bool> weak)
    {
        var type = RelationType.Parse(edge.Type);
        if (!IsState(type.Core) || Bears(edge, history, TimeLens.Present with { Living = living }, weak)) return null;
        var last = edge.Sources.Select(Order).DefaultIfEmpty().Max();
        var changes = Changes(edge, type, history, living, weak).Select(c => c.Source);
        // The first one after it was last said to be so
        return changes.Concat(edge.Sources.Where(s => s.Provenance?.When?.Relation == FactTime.Until))
            .Where(s => Order(s).CompareTo(last) >= 0).OrderBy(Order).FirstOrDefault() ?? changes.OrderBy(Order).LastOrDefault();
    }

    /// <summary>The assertion of the event that began the state, if one was told.</summary>
    public static EdgeSource? Beginning(SemanticEdge edge, FactHistory history, bool living) =>
        Counted(edge, RelationType.Parse(edge.Type), history, TimeLens.Any with { Living = living })
            .Where(s => s.Provenance?.When?.Relation == FactTime.Since).OrderBy(Order).LastOrDefault();

    /// <summary>The assertions the question can use: where someone lives is told by "lives in" and by moving house, not by where they were seen.</summary>
    private static List<EdgeSource> Counted(SemanticEdge edge, RelationType type, FactHistory history, TimeLens lens)
    {
        if (!lens.Living || !IsPlace(type.Core)) return edge.Sources;
        var lives = history.Edges.Where(e => RelationType.Parse(e.Type).Core == "LIVE").Select(e => e.ToNodeId).ToHashSet(StringComparer.Ordinal);
        return edge.Sources.Where(s => s.Provenance is { } p && (p.ScriptId == Relocation || lives.Contains(p.ParseNodeId))).ToList();
    }

    private static bool LeftLater(SemanticEdge edge, List<EdgeSource> sources, FactHistory history, TimeLens lens, Func<SemanticEdge, bool> weak)
    {
        // In "moved from Ohio to Texas", Texas came after Ohio
        (DateTime, int, int) Rank(EdgeSource source)
        {
            var (time, sentence) = Order(source);
            return (time, sentence, source.Provenance?.When?.Relation == FactTime.Until ? 0 : 1);
        }
        var last = sources.Where(s => s.Provenance?.When?.Relation != FactTime.Future).Select(Rank).DefaultIfEmpty().Max();
        return history.Edges.Any(e => e.FromNodeId == edge.FromNodeId && e.ToNodeId != edge.ToNodeId && RelationType.Parse(e.Type) is { Wrappers.Count: 0 } type && IsPlace(type.Core)
            && !history.IsWithin(edge.ToNodeId, e.ToNodeId) && !history.IsWithin(e.ToNodeId, edge.ToNodeId)
            && Counted(e, type, history, lens).Where(s => s.Provenance?.When?.Relation != FactTime.Future).Select(Rank).DefaultIfEmpty().Max().CompareTo(last) > 0
            && !Bears(e, history, TimeLens.Present with { Living = lens.Living }, weak));
    }

    /// <summary>
    /// Whether it held at some moment of the days asked about. A plain statement shows it for the day it was made, and, once a
    /// change is known to have ended it, for the days up to that change. A change is as old as it says, else as its sentence.
    /// </summary>
    private static bool HeldDuring(EdgeSource source, DateTime from, DateTime to, bool generic, List<Change> changes)
    {
        var when = source.Provenance?.When;
        DateTime Of(EdgeSource s) => s.Provenance?.When?.From ?? s.Timestamp;
        var end = changes.Where(c => c.Ends(source)).Select(c => (DateTime?)Of(c.Source)).Min();
        return when?.Relation switch
        {
            null => generic || source.Timestamp < to && (source.Timestamp >= from || end > from),
            FactTime.Past => when.From is { } start && when.To is { } last && start < to && last > from,
            // Started before the time asked about, as far as that is known, and not over by then
            FactTime.Since => (when.To ?? source.Timestamp) <= from && (end == null || end > from),
            _ => false
        };
    }

    /// <param name="Elsewhere">It ends the state by placing the thing somewhere else, which one sentence can do twice over ("into the house in Ohio").</param>
    private sealed record Change(EdgeSource Source, bool Elsewhere)
    {
        public bool Ends(EdgeSource source)
        {
            // "Dustin's old car" after he sold it still names the car; it does not say he has it back
            if (source.Provenance?.When?.Relation == FactTime.Undated) return true;
            var later = Order(Source).CompareTo(Order(source));
            return Elsewhere ? later > 0 : later >= 0;
        }
    }

    /// <summary>
    /// Changes that bear on this edge: "since" assertions of the plain or denied form of the same relation between the same
    /// two; for a place, also of being anywhere else, and of having left a place this one lies in.
    /// </summary>
    private static List<Change> Changes(SemanticEdge edge, RelationType type, FactHistory history, bool living, Func<SemanticEdge, bool> weak)
    {
        var changes = new List<Change>();
        var place = IsPlace(type.Core) && type.Wrappers.Count == 0;
        foreach (var other in history.Edges.Where(e => e.FromNodeId == edge.FromNodeId && e.Id != edge.Id && (!weak(e) || weak(edge))))
        {
            var kind = RelationType.Parse(other.Type);
            if (!kind.Wrappers.All(w => w == "NOT")) continue;
            var denied = kind.Wrappers.Count > 0;
            var same = other.ToNodeId == edge.ToNodeId && kind.Core == type.Core && other.Type != edge.Type;
            var left = place && denied && IsPlace(kind.Core) && (kind.Core is "BE_SOMEWHERE" or "INSIDE") && history.IsWithin(edge.ToNodeId, other.ToNodeId);
            var elsewhere = place && !denied && IsPlace(kind.Core) && !history.IsWithin(edge.ToNodeId, other.ToNodeId) && !history.IsWithin(other.ToNodeId, edge.ToNodeId);
            if (!same && !left && !elsewhere) continue;
            changes.AddRange(other.Sources
                .Where(s => s.Provenance?.When?.Relation == FactTime.Since && !(living && IsPlace(type.Core) && s.Provenance.ScriptId != Relocation))
                .Select(s => new Change(s, elsewhere)));
        }
        return changes;
    }

    private static bool Replaced(EdgeSource source, List<Change> changes) => changes.Any(c => c.Ends(source));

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

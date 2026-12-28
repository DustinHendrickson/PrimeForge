namespace PrimeForge;

/// <summary>
/// Who a name in a sentence means. A name is a label many can share, so it is looked up, not turned into an identity.
/// </summary>
public class NameDecision
{
    /// <summary>The one meant, or the first guess while Status is open.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Known as a place (things are in it), known as someone, or null: nothing tells.</summary>
    public bool? Place { get; set; }

    /// <summary>Null when there was nothing to decide.</summary>
    public Choice? Choice { get; set; }
}

/// <summary>One of those who share a name.</summary>
public class NamedEntity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>What tells this one apart: "doctor, Ohio".</summary>
    public string Details { get; set; } = string.Empty;
    public int Facts { get; set; }

    /// <summary>Entries a person said were this one too; each can be separated again.</summary>
    public List<string> JoinedFrom { get; set; } = new();
}

/// <summary>Telling those with one name apart, in words.</summary>
public static class Identities
{
    /// <summary>Descriptions that fit nearly anyone and so tell nobody apart.</summary>
    public static readonly HashSet<string> Broad = new(StringComparer.OrdinalIgnoreCase)
    {
        "person", "people", "human", "man", "woman", "boy", "girl", "child", "someone", "guy", "name"
    };

    public static bool IsName(string name) => name.Length > 1 && char.IsUpper(name[0]);

    public static bool Said(SemanticEdge edge) => edge.Sources.Any(s => s.SourceId != SemanticGraphService.LexiconSourceId);

    /// <summary>Something known about someone. That one is not the other ("another Dustin") is no more than telling them apart.</summary>
    public static bool Tells(SemanticEdge edge) => edge.Type != "OTHER" && Said(edge);

    /// <summary>Everyone called that who anything is known about, oldest id first.</summary>
    public static async Task<List<SemanticNode>> NamedAsync(IFactReader memory, string name)
    {
        var found = (await memory.FindNamedAsync(name)).ToList();
        // A speaker is known by an id before anyone uses the name
        var plain = SemanticNode.BuildId(name);
        if (found.All(n => n.Id != plain) && await memory.GetNodeAsync(plain) is { Scope: EdgeScope.Instance } speaker) found.Add(speaker);
        return found.Where(n => n.Scope == EdgeScope.Instance).OrderBy(n => n.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>"doctor, Ohio": kinds first, then where, then whatever else there is.</summary>
    public static async Task<string> DetailsAsync(IFactReader memory, string id)
    {
        var kinds = new List<string>();
        var places = new List<string>();
        var looks = new List<string>();
        var rest = new List<string>();
        var history = await FactHistory.LoadAsync(id, memory.GetEdgesForNodeAsync);
        foreach (var edge in history.Edges.Where(e => Said(e) && !Story(e.FromNodeId) && !Story(e.ToNodeId)))
        {
            var otherId = edge.FromNodeId == id ? edge.ToNodeId : edge.FromNodeId;
            if (otherId == id) continue;
            var other = (await memory.GetNodeAsync(otherId))?.Name is { Length: > 0 } known ? known : otherId;
            if (edge.FromNodeId == id && edge.Type == "IS") { if (!Broad.Contains(other)) kinds.Add(other); }
            else if (edge.FromNodeId == id && edge.Type is "BE_SOMEWHERE" or "INSIDE")
            {
                if (FactTimeline.Bears(edge, history, TimeLens.Present, _ => false)) places.Add(other);
            }
            else if (edge.FromNodeId == id && edge.Type == "DESCRIPTOR") looks.Add(other);
            else if (edge.Type is "HAS" or "MEET" or "SEE" or "LIKE") rest.Add(edge.FromNodeId == id ? $"{Verb(edge.Type)} {other}" : $"{other} {Verb(edge.Type)} them");
        }
        var told = kinds.Distinct().Take(2).Concat(places.Distinct().Take(1)).ToList();
        if (told.Count == 0) told = looks.Distinct().Take(1).Concat(rest.Distinct().Take(1)).ToList();
        return string.Join(", ", told);
    }

    private static string Verb(string type) => type switch { "HAS" => "has", "MEET" => "met", "SEE" => "saw", _ => "likes" };

    private static bool Story(string id) => id.StartsWith("story:", StringComparison.Ordinal);

    /// <summary>The name, and when others share it, what tells this one apart: "Dustin (doctor, Ohio)".</summary>
    public static async Task<string> LabelAsync(IFactReader memory, string id, string name)
    {
        if (!IsName(name)) return name;
        var sharers = await NamedAsync(memory, name);
        if (sharers.Count < 2) return name;
        var active = 0;
        foreach (var node in sharers.Take(8))
            if ((await memory.GetEdgesForNodeAsync(node.Id)).Any(Tells) && ++active > 1) break;
        if (active < 2) return name;
        return await DetailsAsync(memory, id) is { Length: > 0 } details ? $"{name} ({details})" : name;
    }
}

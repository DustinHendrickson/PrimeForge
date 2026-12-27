namespace PrimeForge;

public class ThingInstance
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
}

public class ThingTypical
{
    public string Typ { get; set; } = string.Empty;
}

/// <summary>
/// An event or state described by one clause, with its argument roles, time and location.
/// Stored in the graph as a story node with role edges (EVENT, ACTOR, OBJECT, RECIPIENT, ATTRIBUTE, LOCATION, TARGET,
/// SOURCE, INSTRUMENT, TIME, CONTENT).
/// </summary>
public class StoryInstance
{
    public string InstanceId { get; set; } = string.Empty;

    /// <summary>Edge ids of the facts this story produced.</summary>
    public List<string> Facts { get; set; } = new();

    public TimeChunk? Time { get; set; }
    public LocationChunk? Location { get; set; }

    /// <summary>Verb lemma (eat, think, be).</summary>
    public string Event { get; set; } = string.Empty;

    /// <summary>Prime the event expresses (DO, THINK, MOVE, BE...).</summary>
    public string Prime { get; set; } = string.Empty;

    public string Mood { get; set; } = "declarative";

    /// <summary>past / present / future: the verb's tense, or for an infinitive ("used to own") the tense of the verb above it.</summary>
    public string Tense { get; set; } = "present";

    /// <summary>Operators in force for this clause, outermost first (e.g. IF, NOT).</summary>
    public List<string> Operators { get; set; } = new();

    /// <summary>Role → node ids.</summary>
    public Dictionary<string, List<string>> Roles { get; set; } = new();

    public string? ParentInstanceId { get; set; }

    /// <summary>How this clause relates to its parent: root, advcl, ccomp, xcomp, conj, relcl.</summary>
    public string Relation { get; set; } = "root";

    public string? Marker { get; set; }
}

public class TimeChunk
{
    public string Value { get; set; } = string.Empty;

    /// <summary>before / after / now / duration / habitual / point, relative to the moment of speaking.</summary>
    public string Relation { get; set; } = "point";
}

public class LocationChunk
{
    public string Value { get; set; } = string.Empty;

    /// <summary>The spatial prime relating the event to the place (INSIDE, ABOVE, NEAR...).</summary>
    public string Relation { get; set; } = string.Empty;
}

public class Descriptor
{
    public string Desc { get; set; } = string.Empty;
}

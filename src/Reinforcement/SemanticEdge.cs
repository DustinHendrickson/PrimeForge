namespace PrimeForge;

public enum ReinforcementSignal
{
    /// <summary>A Prime Script created or restated the fact.</summary>
    Assertion,
    /// <summary>The two concepts appeared together in the same story instance.</summary>
    CoOccurrence,
    /// <summary>The edge helped answer a query.</summary>
    SuccessfulUse,
    /// <summary>Propagated from a matching Instance edge.</summary>
    Generalization
}

public enum EdgeScope
{
    /// <summary>About a specific individual, e.g. "Sundance" (dog-42).</summary>
    Instance,
    /// <summary>About a kind in general, e.g. "dog".</summary>
    Typical
}

/// <summary>
/// A relationship between two concepts, created by Prime Scripts and strengthened by use.
/// Confidence (is it true?) and Strength (how associated / recallable is it?) are deliberately separate:
/// Confidence only moves with new independent Sources, Strength moves with every access.
/// Strength is not stored; it is computed lazily from AccessHistory by IReinforcementEngine.
/// </summary>
public class SemanticEdge
{
    public string Id { get; set; } = string.Empty;
    public string FromNodeId { get; set; } = string.Empty;
    public string ToNodeId { get; set; } = string.Empty;

    /// <summary>The prime relation as written by the script, e.g. IS, HAS, DESCRIPTOR, on(thing, surface).</summary>
    public string Type { get; set; } = string.Empty;

    public EdgeScope Scope { get; set; } = EdgeScope.Typical;

    /// <summary>0..1, noisy-OR over the best reliability of each distinct source.</summary>
    public double Confidence { get; set; }

    public int ReinforcementCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastAccessedAt { get; set; }

    /// <summary>Most recent accesses, oldest first, capped at ReinforcementConfig.MaxAccessHistory.</summary>
    public List<EdgeAccess> AccessHistory { get; set; } = new();

    /// <summary>Number of accesses folded out of AccessHistory once the cap was reached.</summary>
    public int EvictedAccessCount { get; set; }

    /// <summary>Summed weight of the folded-out accesses (used by the Petrov approximation).</summary>
    public double EvictedAccessWeight { get; set; }

    public List<EdgeSource> Sources { get; set; } = new();

    public Dictionary<string, string> Metadata { get; set; } = new();

    public static string BuildId(string fromNodeId, string type, string toNodeId) => $"{fromNodeId}|{type}|{toNodeId}";
}

/// <summary>
/// One reinforcement event. Together with EvictedAccess* these fully explain an edge's Strength.
/// </summary>
public class EdgeAccess
{
    public DateTime Timestamp { get; set; }
    public ReinforcementSignal Signal { get; set; }
    public double Weight { get; set; }
    public string? SourceId { get; set; }

    /// <summary>For Generalization events: the Instance edge that triggered this one.</summary>
    public string? OriginEdgeId { get; set; }
}

/// <summary>
/// Provenance for an asserted fact. SourceId identifies an independent source (document, speaker, feed);
/// restating from the same SourceId does not raise Confidence.
/// </summary>
public class EdgeSource
{
    public string SourceId { get; set; } = string.Empty;
    public string RawText { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }

    /// <summary>0..1; null means ReinforcementConfig.DefaultSourceReliability.</summary>
    public double? Reliability { get; set; }

    public ProvenanceInfo? Provenance { get; set; }
}

public class SemanticNode
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public EdgeScope Scope { get; set; } = EdgeScope.Typical;

    public static string BuildId(string name) => name.Trim().ToLowerInvariant();
}

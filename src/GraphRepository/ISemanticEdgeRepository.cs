namespace PrimeForge;

/// <summary>
/// Persistence for reinforced semantic edges. UpsertAndReinforceAsync is atomic per edge:
/// an edge that already exists (same from / type / to) is reinforced, never duplicated.
/// </summary>
public interface ISemanticEdgeRepository
{
    Task EnsureSchemaAsync();

    Task<SemanticEdge> UpsertAndReinforceAsync(EdgeUpsertRequest request);

    Task<SemanticEdge?> GetEdgeAsync(string fromNodeId, string type, string toNodeId);

    Task<SemanticNode?> GetNodeAsync(string nodeId);

    /// <summary>All edges touching the node, in either direction, ordered by edge id.</summary>
    Task<IReadOnlyList<SemanticEdge>> GetEdgesForNodeAsync(string nodeId);

    /// <summary>Typical nodes the instance IS, ordered by id (dog-42 IS dog -> "dog").</summary>
    Task<IReadOnlyList<string>> GetTypicalsOfAsync(string instanceNodeId);

    /// <summary>"Everything we know about X, with sources."</summary>
    Task<IReadOnlyList<EdgeFact>> GetKnowledgeAboutAsync(string nodeId);

    /// <summary>"Top-N strongest associations of X."</summary>
    Task<IReadOnlyList<EdgeFact>> GetStrongestAssociationsAsync(string nodeId, int topN);

    /// <summary>"Facts with high strength but low confidence" (possible misinformation). Only edges with at least one source.</summary>
    Task<IReadOnlyList<EdgeFact>> GetHighStrengthLowConfidenceAsync(double minRetrievalProbability, double maxConfidence, int limit);

    /// <summary>Every edge, seen from its source end, most recently used first, at most limit (for browsing memory).</summary>
    Task<IReadOnlyList<EdgeFact>> GetRecentFactsAsync(int limit);

    /// <summary>The edge with this id (from|type|to), or null.</summary>
    Task<SemanticEdge?> GetEdgeByIdAsync(string edgeId);

    /// <summary>
    /// A reviewer's correction: replaces the edge's sources and metadata and recomputes its confidence from the sources
    /// left. Strength (the access history) is untouched. Null when there is no such edge.
    /// </summary>
    Task<SemanticEdge?> ReviseAsync(string edgeId, IReadOnlyList<EdgeSource> sources, IReadOnlyDictionary<string, string> metadata);

    /// <summary>Removes the edge (a misreading with no source left). False when there was none.</summary>
    Task<bool> DeleteEdgeAsync(string edgeId);

    /// <summary>Re-weighs one source everywhere: every claim it made takes the new reliability, and confidence is recomputed. Returns the edges changed.</summary>
    Task<int> SetSourceReliabilityAsync(string sourceId, double reliability);
}

/// <summary>A graph this process owns (in memory or in a local file): it can be listed whole and wiped.</summary>
public interface ILocalGraph : ISemanticEdgeRepository
{
    /// <summary>Forgets everything (the demo's Start over).</summary>
    void Clear();

    /// <summary>Every edge, ordered by id (for inspection and tests).</summary>
    IReadOnlyList<SemanticEdge> AllEdges();
}

public class EdgeUpsertRequest
{
    public SemanticNode From { get; set; } = new();
    public SemanticNode To { get; set; } = new();
    public string Type { get; set; } = string.Empty;
    public EdgeScope Scope { get; set; } = EdgeScope.Typical;

    /// <summary>Prebuilt by IReinforcementEngine.CreateAccess / CreateGeneralizationAccess.</summary>
    public EdgeAccess Access { get; set; } = new();

    /// <summary>Provenance; only appended (and only affects Confidence) for Assertion accesses.</summary>
    public EdgeSource? Source { get; set; }

    /// <summary>Set on create only.</summary>
    public Dictionary<string, string> Metadata { get; set; } = new();
}

public class EdgeFact
{
    public SemanticEdge Edge { get; set; } = new();

    /// <summary>The node on the other end, relative to the queried node.</summary>
    public string OtherNodeId { get; set; } = string.Empty;

    public bool Outgoing { get; set; }
    public double Activation { get; set; }
    public double RetrievalProbability { get; set; }
}

namespace PrimeForge;

/// <summary>
/// Turns Prime Script output into reinforced graph edges: asserts (upsert + reinforce), generalizes
/// Instance edges to their Typical counterparts, and records co-occurrence within a story instance.
/// </summary>
public interface ISemanticGraphService
{
    Task<EdgeReinforcementResult> AssertEdgeAsync(SemanticNode from, SemanticNode to, string type, EdgeSource source,
        Dictionary<string, string>? metadata = null);

    /// <summary>Reinforces an existing edge (CoOccurrence, SuccessfulUse, or a restated Assertion). Returns null if the edge does not exist.</summary>
    Task<EdgeReinforcementResult?> ReinforceExistingAsync(string fromNodeId, string type, string toNodeId,
        ReinforcementSignal signal, EdgeSource? source = null);

    /// <summary>Writes every triple in the result, then reinforces pre-existing edges among co-mentioned concepts.</summary>
    /// <param name="saidAt">When the sentence was said, if that was not now (its reading was settled later).</param>
    Task<SemanticResultReinforcement> ApplySemanticResultAsync(SemanticResult result, string sourceId, string rawText, double? reliability = null,
        DocumentRef? document = null, DateTime? saidAt = null);
}

public class EdgeReinforcementResult
{
    public SemanticEdge Edge { get; set; } = new();
    public EdgeAccess Access { get; set; } = new();

    /// <summary>Typical edges that were partially reinforced because Edge is an Instance edge.</summary>
    public List<SemanticEdge> GeneralizedEdges { get; set; } = new();
}

public class SemanticResultReinforcement
{
    public List<EdgeReinforcementResult> Asserted { get; set; } = new();
    public List<EdgeReinforcementResult> CoOccurred { get; set; } = new();
}

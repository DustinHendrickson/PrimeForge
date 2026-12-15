namespace PrimeForge;

public interface ISpreadingActivationEngine
{
    /// <summary>
    /// Spreads activation from the seeds along edges (both directions) in proportion to each edge's
    /// retrieval probability. Returns non-seed nodes at or above threshold, strongest first (ties by node id).
    /// </summary>
    /// <param name="edgeTypes">Optional filter on SemanticEdge.Type (case-insensitive); null means all types.</param>
    Task<IReadOnlyList<ActivatedNode>> ActivateAsync(IEnumerable<string> seedNodeIds, int maxDepth, double threshold,
        IReadOnlyCollection<string>? edgeTypes = null);
}

public class ActivatedNode
{
    public string NodeId { get; set; } = string.Empty;
    public double Activation { get; set; }

    /// <summary>Hop count at which the node was first reached.</summary>
    public int Depth { get; set; }

    /// <summary>Every transfer that makes up Activation, so the ranking can be explained.</summary>
    public List<ActivationContribution> Contributions { get; set; } = new();
}

public class ActivationContribution
{
    public string FromNodeId { get; set; } = string.Empty;
    public string EdgeId { get; set; } = string.Empty;
    public string EdgeType { get; set; } = string.Empty;
    public double EdgeRetrievalProbability { get; set; }
    public double Amount { get; set; }
    public int Depth { get; set; }
}

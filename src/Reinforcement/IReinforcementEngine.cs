namespace PrimeForge;

public interface IReinforcementEngine
{
    /// <summary>
    /// Records a reinforcement event on the edge. Assertions with a source also extend Sources
    /// and recompute Confidence; every signal extends AccessHistory (and so Strength).
    /// </summary>
    EdgeAccess Reinforce(SemanticEdge edge, ReinforcementSignal signal, EdgeSource? source = null);

    /// <summary>
    /// Partially reinforces a Typical edge because its matching Instance edge was reinforced.
    /// Weight = GeneralizationRate * originAccess.Weight. Confidence is not touched.
    /// </summary>
    EdgeAccess Generalize(SemanticEdge typicalEdge, SemanticEdge instanceEdge, EdgeAccess originAccess);

    /// <summary>Builds the access event Reinforce would record, without applying it (used by store-side upserts).</summary>
    EdgeAccess CreateAccess(ReinforcementSignal signal, EdgeSource? source = null);

    /// <summary>Builds the access event Generalize would record, without applying it.</summary>
    EdgeAccess CreateGeneralizationAccess(string instanceEdgeId, EdgeAccess originAccess);

    /// <summary>Applies a prebuilt access event (and, for assertions, its source) to the edge.</summary>
    void Apply(SemanticEdge edge, EdgeAccess access, EdgeSource? source = null);

    /// <summary>Lazily computed base-level activation, explained per access, as of the clock's now.</summary>
    EdgeStrength GetStrength(SemanticEdge edge);

    EdgeStrength GetStrength(SemanticEdge edge, DateTime at);

    double ComputeConfidence(IEnumerable<EdgeSource> sources);

    double RetrievalProbability(double activation);
}

/// <summary>
/// Explainable Strength: Activation = ln(sum of Contributions + EvictedContribution).
/// </summary>
public class EdgeStrength
{
    public string EdgeId { get; set; } = string.Empty;
    public DateTime ComputedAt { get; set; }

    /// <summary>ACT-R base-level activation; negative infinity when the edge was never accessed.</summary>
    public double Activation { get; set; } = double.NegativeInfinity;

    /// <summary>0..1, sigmoid of Activation; the value spreading activation flows through.</summary>
    public double RetrievalProbability { get; set; }

    public List<StrengthContribution> Contributions { get; set; } = new();

    /// <summary>Petrov-approximated contribution of accesses folded out of AccessHistory.</summary>
    public double EvictedContribution { get; set; }
}

public class StrengthContribution
{
    public DateTime Timestamp { get; set; }
    public ReinforcementSignal Signal { get; set; }
    public double Weight { get; set; }
    public double AgeUnits { get; set; }

    /// <summary>Weight * AgeUnits^-d.</summary>
    public double Value { get; set; }

    public string? SourceId { get; set; }
    public string? OriginEdgeId { get; set; }
}

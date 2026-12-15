namespace PrimeForge;

/// <summary>
/// Hebbian-style reinforcement with ACT-R base-level decay.
///   Strength:   A = ln( sum_j w_j * t_j^-d )      (t_j = age of access j in DecayTimeUnit)
///   Retrieval:  P = 1 / (1 + e^(-(A - tau) / s))
///   Confidence: C = 1 - prod_s (1 - r_s)          (r_s = best reliability of each distinct SourceId)
/// All of it is a pure function of the edge's recorded events and the clock.
/// </summary>
public class ReinforcementEngine : IReinforcementEngine
{
    private readonly ReinforcementConfig _config;
    private readonly IClock _clock;

    public ReinforcementEngine(ReinforcementConfig config, IClock clock)
    {
        if (config.DecayRate <= 0 || config.DecayRate >= 1)
            throw new ArgumentOutOfRangeException(nameof(config), "DecayRate must be in (0, 1).");
        _config = config;
        _clock = clock;
    }

    public EdgeAccess Reinforce(SemanticEdge edge, ReinforcementSignal signal, EdgeSource? source = null)
    {
        var access = CreateAccess(signal, source);
        Apply(edge, access, source);
        return access;
    }

    public EdgeAccess Generalize(SemanticEdge typicalEdge, SemanticEdge instanceEdge, EdgeAccess originAccess)
    {
        var access = CreateGeneralizationAccess(instanceEdge.Id, originAccess);
        Apply(typicalEdge, access);
        return access;
    }

    public EdgeAccess CreateAccess(ReinforcementSignal signal, EdgeSource? source = null)
    {
        if (signal == ReinforcementSignal.Generalization)
            throw new ArgumentException("Use CreateGeneralizationAccess for Generalization signals.", nameof(signal));

        return new EdgeAccess
        {
            Timestamp = _clock.UtcNow,
            Signal = signal,
            Weight = _config.WeightFor(signal),
            SourceId = source?.SourceId
        };
    }

    public EdgeAccess CreateGeneralizationAccess(string instanceEdgeId, EdgeAccess originAccess)
    {
        return new EdgeAccess
        {
            Timestamp = _clock.UtcNow,
            Signal = ReinforcementSignal.Generalization,
            Weight = originAccess.Weight * _config.GeneralizationRate,
            SourceId = originAccess.SourceId,
            OriginEdgeId = instanceEdgeId
        };
    }

    public void Apply(SemanticEdge edge, EdgeAccess access, EdgeSource? source = null)
    {
        RecordAccess(edge, access);

        // Only assertions are evidence of truth; co-occurrence, use and generalization are evidence of association.
        if (access.Signal == ReinforcementSignal.Assertion && source != null)
        {
            edge.Sources.Add(source);
            edge.Confidence = ComputeConfidence(edge.Sources);
        }
    }

    public EdgeStrength GetStrength(SemanticEdge edge) => GetStrength(edge, _clock.UtcNow);

    public EdgeStrength GetStrength(SemanticEdge edge, DateTime at)
    {
        var d = _config.DecayRate;
        var strength = new EdgeStrength { EdgeId = edge.Id, ComputedAt = at };

        foreach (var access in edge.AccessHistory)
        {
            var age = AgeUnits(access.Timestamp, at);
            strength.Contributions.Add(new StrengthContribution
            {
                Timestamp = access.Timestamp,
                Signal = access.Signal,
                Weight = access.Weight,
                AgeUnits = age,
                Value = access.Weight * Math.Pow(age, -d),
                SourceId = access.SourceId,
                OriginEdgeId = access.OriginEdgeId
            });
        }

        strength.EvictedContribution = EvictedContribution(edge, at);

        var sum = strength.Contributions.Sum(c => c.Value) + strength.EvictedContribution;
        strength.Activation = sum > 0 ? Math.Log(sum) : double.NegativeInfinity;
        strength.RetrievalProbability = RetrievalProbability(strength.Activation);
        return strength;
    }

    public double ComputeConfidence(IEnumerable<EdgeSource> sources)
    {
        var disbelief = sources
            .GroupBy(s => s.SourceId, StringComparer.Ordinal)
            .Select(g => g.Max(s => Math.Clamp(s.Reliability ?? _config.DefaultSourceReliability, 0.0, 1.0)))
            .Aggregate(1.0, (product, reliability) => product * (1.0 - reliability));
        return 1.0 - disbelief;
    }

    public double RetrievalProbability(double activation)
    {
        if (double.IsNegativeInfinity(activation)) return 0.0;
        return 1.0 / (1.0 + Math.Exp(-(activation - _config.RetrievalThreshold) / _config.RetrievalNoise));
    }

    private void RecordAccess(SemanticEdge edge, EdgeAccess access)
    {
        if (edge.ReinforcementCount == 0 && edge.AccessHistory.Count == 0)
            edge.CreatedAt = access.Timestamp;

        edge.AccessHistory.Add(access);
        edge.ReinforcementCount++;
        edge.LastAccessedAt = access.Timestamp;

        while (edge.AccessHistory.Count > _config.MaxAccessHistory)
        {
            var oldest = edge.AccessHistory[0];
            edge.AccessHistory.RemoveAt(0);
            edge.EvictedAccessCount++;
            edge.EvictedAccessWeight += oldest.Weight;
        }
    }

    /// <summary>
    /// Petrov (2006) hybrid approximation for accesses no longer kept verbatim, assuming they were
    /// spread evenly between the edge's creation (age tn) and the oldest retained access (age tk):
    ///   W * (tn^(1-d) - tk^(1-d)) / ((1-d) * (tn - tk))
    /// </summary>
    private double EvictedContribution(SemanticEdge edge, DateTime at)
    {
        if (edge.EvictedAccessCount == 0 || edge.EvictedAccessWeight <= 0) return 0.0;

        var d = _config.DecayRate;
        var tn = AgeUnits(edge.CreatedAt, at);
        var tk = edge.AccessHistory.Count > 0 ? AgeUnits(edge.AccessHistory[0].Timestamp, at) : tn;
        if (tn - tk < 1e-9)
            return edge.EvictedAccessWeight * Math.Pow(tn, -d);
        return edge.EvictedAccessWeight * (Math.Pow(tn, 1 - d) - Math.Pow(tk, 1 - d)) / ((1 - d) * (tn - tk));
    }

    private double AgeUnits(DateTime timestamp, DateTime at)
    {
        var age = (at - timestamp).TotalMilliseconds / _config.DecayTimeUnit.TotalMilliseconds;
        return Math.Max(age, _config.MinAgeUnits);
    }
}

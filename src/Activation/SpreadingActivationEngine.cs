namespace PrimeForge;

/// <summary>
/// Breadth-first spreading activation. Each node fires once, at the depth it is first reached, passing
///   transfer = incoming * P(edge) * SpreadHopDecay
/// to each neighbour. Later arrivals still add to a node's total but do not make it fire again, so
/// activation cannot echo back and forth. Transfers below threshold are dropped. Seeds are never targets, and hub
/// concepts in ReinforcementConfig.NonPropagatingNodes are reached but never fire.
/// Iteration is in ordinal id order, so results are deterministic.
/// </summary>
public class SpreadingActivationEngine : ISpreadingActivationEngine
{
    private readonly ISemanticEdgeRepository _repository;
    private readonly IReinforcementEngine _engine;
    private readonly ReinforcementConfig _config;

    public SpreadingActivationEngine(ISemanticEdgeRepository repository, IReinforcementEngine engine, ReinforcementConfig config)
    {
        _repository = repository;
        _engine = engine;
        _config = config;
    }

    public async Task<IReadOnlyList<ActivatedNode>> ActivateAsync(IEnumerable<string> seedNodeIds, int maxDepth, double threshold,
        IReadOnlyCollection<string>? edgeTypes = null)
    {
        var seeds = seedNodeIds.ToHashSet(StringComparer.Ordinal);
        var typeFilter = edgeTypes == null ? null : new HashSet<string>(edgeTypes, StringComparer.OrdinalIgnoreCase);
        var results = new Dictionary<string, ActivatedNode>(StringComparer.Ordinal);
        var fired = new HashSet<string>(seeds, StringComparer.Ordinal);

        var frontier = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var seed in seeds) frontier[seed] = _config.SeedActivation;

        for (var depth = 1; depth <= maxDepth && frontier.Count > 0; depth++)
        {
            var next = new SortedDictionary<string, double>(StringComparer.Ordinal);

            foreach (var (nodeId, incoming) in frontier)
            {
                foreach (var edge in await _repository.GetEdgesForNodeAsync(nodeId))
                {
                    if (typeFilter != null && !typeFilter.Contains(edge.Type)) continue;

                    var other = edge.FromNodeId == nodeId ? edge.ToNodeId : edge.FromNodeId;
                    if (other == nodeId || seeds.Contains(other)) continue;

                    var probability = _engine.GetStrength(edge).RetrievalProbability;
                    var transfer = incoming * probability * _config.SpreadHopDecay;
                    if (transfer < threshold) continue;

                    if (!results.TryGetValue(other, out var activated))
                    {
                        activated = new ActivatedNode { NodeId = other, Depth = depth };
                        results[other] = activated;
                    }
                    activated.Activation += transfer;
                    activated.Contributions.Add(new ActivationContribution
                    {
                        FromNodeId = nodeId,
                        EdgeId = edge.Id,
                        EdgeType = edge.Type,
                        EdgeRetrievalProbability = probability,
                        Amount = transfer,
                        Depth = depth
                    });

                    if (!fired.Contains(other) && !_config.NonPropagatingNodes.Contains(other))
                        next[other] = next.GetValueOrDefault(other) + transfer;
                }
            }

            fired.UnionWith(next.Keys);
            frontier = next;
        }

        return results.Values
            .Where(n => n.Activation >= threshold)
            .OrderByDescending(n => n.Activation)
            .ThenBy(n => n.NodeId, StringComparer.Ordinal)
            .ToList();
    }
}

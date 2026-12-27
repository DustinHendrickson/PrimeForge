using System.Text.Json;

namespace PrimeForge;

/// <summary>
/// Deterministic in-process store with the same semantics as Neo4jSemanticEdgeRepository.
/// Used by unit tests and as a fallback when no graph database is configured.
/// Returns copies so callers cannot mutate stored state without going through UpsertAndReinforceAsync.
/// </summary>
public class InMemorySemanticEdgeRepository : ILocalGraph
{
    private readonly IReinforcementEngine _engine;
    private readonly Dictionary<string, SemanticNode> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<SemanticNode>> _named = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, SemanticEdge> _edges = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    public InMemorySemanticEdgeRepository(IReinforcementEngine engine)
    {
        _engine = engine;
    }

    public Task EnsureSchemaAsync() => Task.CompletedTask;

    public Task<SemanticEdge> UpsertAndReinforceAsync(EdgeUpsertRequest request)
    {
        lock (_lock)
        {
            foreach (var node in new[] { request.From, request.To })
            {
                if (_nodes.ContainsKey(node.Id)) continue;
                var copy = _nodes[node.Id] = Copy(node);
                if (!_named.TryGetValue(copy.Name, out var sharers)) _named[copy.Name] = sharers = new List<SemanticNode>();
                sharers.Add(copy);
            }

            var id = SemanticEdge.BuildId(request.From.Id, request.Type, request.To.Id);
            if (!_edges.TryGetValue(id, out var edge))
            {
                edge = new SemanticEdge
                {
                    Id = id,
                    FromNodeId = request.From.Id,
                    ToNodeId = request.To.Id,
                    Type = request.Type,
                    Scope = request.Scope,
                    Metadata = new Dictionary<string, string>(request.Metadata)
                };
                _edges[id] = edge;
            }

            _engine.Apply(edge, request.Access, request.Source);
            return Task.FromResult(Copy(edge));
        }
    }

    public Task<SemanticEdge?> GetEdgeAsync(string fromNodeId, string type, string toNodeId)
    {
        lock (_lock)
        {
            _edges.TryGetValue(SemanticEdge.BuildId(fromNodeId, type, toNodeId), out var edge);
            return Task.FromResult(edge == null ? null : Copy(edge));
        }
    }

    public Task<SemanticNode?> GetNodeAsync(string nodeId)
    {
        lock (_lock)
        {
            _nodes.TryGetValue(nodeId, out var node);
            return Task.FromResult(node == null ? null : Copy(node));
        }
    }

    public Task<IReadOnlyList<SemanticNode>> FindNamedAsync(string name)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<SemanticNode>>(_named.TryGetValue(name, out var sharers) ? sharers.Select(Copy).ToList() : new List<SemanticNode>());
        }
    }

    public Task<IReadOnlyList<SemanticEdge>> GetEdgesForNodeAsync(string nodeId)
    {
        lock (_lock)
        {
            IReadOnlyList<SemanticEdge> edges = _edges.Values
                .Where(e => e.FromNodeId == nodeId || e.ToNodeId == nodeId)
                .Select(Copy)
                .ToList();
            return Task.FromResult(edges);
        }
    }

    public Task<IReadOnlyList<string>> GetTypicalsOfAsync(string instanceNodeId)
    {
        lock (_lock)
        {
            IReadOnlyList<string> typicals = _edges.Values
                .Where(e => e.FromNodeId == instanceNodeId && e.Type == "IS"
                    && _nodes.TryGetValue(e.ToNodeId, out var to) && to.Scope == EdgeScope.Typical)
                .Select(e => e.ToNodeId)
                .Distinct()
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult(typicals);
        }
    }

    public async Task<IReadOnlyList<EdgeFact>> GetKnowledgeAboutAsync(string nodeId)
    {
        var edges = await GetEdgesForNodeAsync(nodeId);
        return edges
            .Select(e => ToFact(e, nodeId))
            .OrderByDescending(f => f.Edge.Confidence)
            .ThenByDescending(f => f.Activation)
            .ThenBy(f => f.Edge.Id, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<EdgeFact>> GetStrongestAssociationsAsync(string nodeId, int topN)
    {
        var edges = await GetEdgesForNodeAsync(nodeId);
        return edges
            .Select(e => ToFact(e, nodeId))
            .OrderByDescending(f => f.Activation)
            .ThenBy(f => f.Edge.Id, StringComparer.Ordinal)
            .Take(topN)
            .ToList();
    }

    public Task<IReadOnlyList<EdgeFact>> GetHighStrengthLowConfidenceAsync(double minRetrievalProbability, double maxConfidence, int limit)
    {
        List<SemanticEdge> edges;
        lock (_lock)
        {
            edges = _edges.Values.Where(e => e.Sources.Count > 0 && e.Confidence <= maxConfidence).Select(Copy).ToList();
        }

        IReadOnlyList<EdgeFact> facts = edges
            .Select(e => ToFact(e, e.FromNodeId))
            .Where(f => f.RetrievalProbability >= minRetrievalProbability)
            .OrderByDescending(f => f.RetrievalProbability - f.Edge.Confidence)
            .ThenBy(f => f.Edge.Id, StringComparer.Ordinal)
            .Take(limit)
            .ToList();
        return Task.FromResult(facts);
    }

    public Task<IReadOnlyList<EdgeFact>> GetRecentFactsAsync(int limit)
    {
        lock (_lock)
        {
            IReadOnlyList<EdgeFact> facts = _edges.Values
                .OrderByDescending(e => e.LastAccessedAt)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .Take(limit)
                .Select(e => ToFact(Copy(e), e.FromNodeId))
                .ToList();
            return Task.FromResult(facts);
        }
    }

    public Task<SemanticEdge?> GetEdgeByIdAsync(string edgeId)
    {
        lock (_lock)
        {
            return Task.FromResult(_edges.TryGetValue(edgeId, out var edge) ? Copy(edge) : null);
        }
    }

    public Task<SemanticEdge?> ReviseAsync(string edgeId, IReadOnlyList<EdgeSource> sources, IReadOnlyDictionary<string, string> metadata)
    {
        lock (_lock)
        {
            if (!_edges.TryGetValue(edgeId, out var edge)) return Task.FromResult<SemanticEdge?>(null);
            edge.Sources = sources.Select(Copy).ToList();
            edge.Metadata = new Dictionary<string, string>(metadata);
            edge.Confidence = _engine.ComputeConfidence(edge.Sources);
            return Task.FromResult<SemanticEdge?>(Copy(edge));
        }
    }

    public Task<bool> DeleteEdgeAsync(string edgeId)
    {
        lock (_lock)
        {
            return Task.FromResult(_edges.Remove(edgeId));
        }
    }

    public Task<int> SetSourceReliabilityAsync(string sourceId, double reliability)
    {
        lock (_lock)
        {
            var changed = 0;
            foreach (var edge in _edges.Values.Where(e => e.Sources.Any(s => s.SourceId == sourceId)))
            {
                foreach (var source in edge.Sources.Where(s => s.SourceId == sourceId)) source.Reliability = reliability;
                edge.Confidence = _engine.ComputeConfidence(edge.Sources);
                changed++;
            }
            return Task.FromResult(changed);
        }
    }

    /// <summary>Forgets everything (the demo's reset).</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _nodes.Clear();
            _named.Clear();
            _edges.Clear();
        }
    }

    /// <summary>Copies of every edge, ordered by id (for inspection and tests).</summary>
    public IReadOnlyList<SemanticEdge> AllEdges()
    {
        lock (_lock)
        {
            return _edges.Values.Select(Copy).ToList();
        }
    }

    private EdgeFact ToFact(SemanticEdge edge, string fromPerspectiveOf)
    {
        var strength = _engine.GetStrength(edge);
        var outgoing = edge.FromNodeId == fromPerspectiveOf;
        return new EdgeFact
        {
            Edge = edge,
            Outgoing = outgoing,
            OtherNodeId = outgoing ? edge.ToNodeId : edge.FromNodeId,
            Activation = strength.Activation,
            RetrievalProbability = strength.RetrievalProbability
        };
    }

    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
}

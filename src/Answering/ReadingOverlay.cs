namespace PrimeForge;

/// <summary>What answering needs from memory: a node, and the edges that touch it.</summary>
public interface IFactReader
{
    Task<SemanticNode?> GetNodeAsync(string nodeId);

    /// <summary>All edges touching the node, in either direction, ordered by edge id.</summary>
    Task<IReadOnlyList<SemanticEdge>> GetEdgesForNodeAsync(string nodeId);

    /// <summary>Every node that goes by exactly this name: a name is a label, and many can share it.</summary>
    Task<IReadOnlyList<SemanticNode>> FindNamedAsync(string name);
}

/// <summary>Memory as it would be if one open sentence were meant one particular way. Nothing is written.</summary>
public sealed class ReadingOverlay : IFactReader
{
    private readonly IFactReader _memory;
    private readonly Dictionary<string, SemanticEdge> _edges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SemanticNode> _nodes = new(StringComparer.Ordinal);

    public ReadingOverlay(IFactReader memory, Interpretation interpretation, SentenceVariant variant)
    {
        _memory = memory;
        foreach (var fact in variant.Facts)
        {
            var id = SemanticEdge.BuildId(fact.ResolvedSubjectId, fact.Type, fact.ResolvedObjectId);
            _edges.TryAdd(id, new SemanticEdge
            {
                Id = id, FromNodeId = fact.ResolvedSubjectId, Type = fact.Type, ToNodeId = fact.ResolvedObjectId, Scope = fact.SubjectScope,
                Confidence = interpretation.Reliability, Metadata = fact.Metadata, CreatedAt = interpretation.RecordedAt,
                Sources = new List<EdgeSource>
                {
                    new()
                    {
                        SourceId = interpretation.SourceId, RawText = interpretation.Sentence, Timestamp = interpretation.RecordedAt,
                        Reliability = interpretation.Reliability, Provenance = fact.Provenance.WithDocument(interpretation.Document)
                    }
                }
            });
            _nodes.TryAdd(fact.ResolvedSubjectId, new SemanticNode { Id = fact.ResolvedSubjectId, Name = fact.Subject, Scope = fact.SubjectScope });
            _nodes.TryAdd(fact.ResolvedObjectId, new SemanticNode { Id = fact.ResolvedObjectId, Name = fact.Object, Scope = fact.ObjectScope });
        }
    }

    public async Task<SemanticNode?> GetNodeAsync(string nodeId) => await _memory.GetNodeAsync(nodeId) ?? _nodes.GetValueOrDefault(nodeId);

    public async Task<IReadOnlyList<SemanticNode>> FindNamedAsync(string name) =>
        (await _memory.FindNamedAsync(name)).Concat(_nodes.Values.Where(n => n.Name == name)).DistinctBy(n => n.Id).ToList();

    public async Task<IReadOnlyList<SemanticEdge>> GetEdgesForNodeAsync(string nodeId)
    {
        var edges = (await _memory.GetEdgesForNodeAsync(nodeId)).ToDictionary(e => e.Id, StringComparer.Ordinal);
        foreach (var held in _edges.Values.Where(e => e.FromNodeId == nodeId || e.ToNodeId == nodeId))
        {
            edges[held.Id] = !edges.TryGetValue(held.Id, out var known) ? held : new SemanticEdge
            {
                Id = known.Id, FromNodeId = known.FromNodeId, Type = known.Type, ToNodeId = known.ToNodeId, Scope = known.Scope, CreatedAt = known.CreatedAt,
                Confidence = Math.Max(known.Confidence, held.Confidence), Metadata = known.Metadata, Sources = known.Sources.Concat(held.Sources).ToList()
            };
        }
        return edges.Values.OrderBy(e => e.Id, StringComparer.Ordinal).ToList();
    }
}

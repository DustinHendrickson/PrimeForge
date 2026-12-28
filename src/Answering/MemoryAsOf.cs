using System.Globalization;

namespace PrimeForge;

/// <summary>
/// Memory as it was at an earlier moment: only what had been read by then, with the confidence it had. Background knowledge
/// (the lexicon's) counts whenever it was written down. Nothing is changed.
/// </summary>
public sealed class MemoryAsOf : IFactReader
{
    private readonly IFactReader _memory;
    private readonly DateTime _moment;
    private readonly IReinforcementEngine _engine;

    public MemoryAsOf(IFactReader memory, DateTime moment, IReinforcementEngine engine)
    {
        _memory = memory;
        _moment = moment.Kind switch { DateTimeKind.Local => moment.ToUniversalTime(), DateTimeKind.Utc => moment, _ => DateTime.SpecifyKind(moment, DateTimeKind.Utc) };
        _engine = engine;
    }

    public Task<SemanticNode?> GetNodeAsync(string nodeId) => _memory.GetNodeAsync(nodeId);

    public Task<IReadOnlyList<SemanticNode>> FindNamedAsync(string name) => _memory.FindNamedAsync(name);

    public async Task<IReadOnlyList<SemanticEdge>> GetEdgesForNodeAsync(string nodeId)
    {
        var then = new List<SemanticEdge>();
        foreach (var edge in await _memory.GetEdgesForNodeAsync(nodeId))
        {
            var metadata = edge.Metadata;
            // A person's verdict counts from when it was given
            if (metadata.TryGetValue("reviewedAt", out var given) && DateTime.TryParse(given, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at) && at > _moment)
                metadata = metadata.Where(m => m.Key != ReviewService.ReviewKey).ToDictionary(m => m.Key, m => m.Value);
            var sources = edge.Sources.Where(s => s.SourceId == SemanticGraphService.LexiconSourceId || s.Timestamp <= _moment).ToList();
            if (metadata == edge.Metadata && sources.Count == edge.Sources.Count && (sources.Count > 0 || edge.CreatedAt <= _moment)) then.Add(edge);
            else if (sources.Count > 0)
                then.Add(new SemanticEdge
                {
                    Id = edge.Id, FromNodeId = edge.FromNodeId, Type = edge.Type, ToNodeId = edge.ToNodeId, Scope = edge.Scope, CreatedAt = edge.CreatedAt,
                    Metadata = metadata, Sources = sources, Confidence = _engine.ComputeConfidence(sources)
                });
        }
        return then;
    }
}

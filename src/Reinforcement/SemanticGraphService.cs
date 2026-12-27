namespace PrimeForge;

public class SemanticGraphService : ISemanticGraphService
{
    /// <summary>Source id for facts derived from word meanings rather than from what a speaker claimed.</summary>
    public const string LexiconSourceId = "lexicon";

    private readonly ISemanticEdgeRepository _repository;
    private readonly IReinforcementEngine _engine;
    private readonly IClock _clock;
    private readonly ReinforcementConfig _config;

    public SemanticGraphService(ISemanticEdgeRepository repository, IReinforcementEngine engine, IClock clock, ReinforcementConfig config)
    {
        _repository = repository;
        _engine = engine;
        _clock = clock;
        _config = config;
    }

    public Task<EdgeReinforcementResult> AssertEdgeAsync(SemanticNode from, SemanticNode to, string type, EdgeSource source,
        Dictionary<string, string>? metadata = null)
    {
        return ReinforceWithGeneralizationAsync(new EdgeUpsertRequest
        {
            From = from,
            To = to,
            Type = type,
            Scope = from.Scope,
            Access = _engine.CreateAccess(ReinforcementSignal.Assertion, source),
            Source = source,
            Metadata = metadata ?? new()
        });
    }

    public async Task<EdgeReinforcementResult?> ReinforceExistingAsync(string fromNodeId, string type, string toNodeId,
        ReinforcementSignal signal, EdgeSource? source = null)
    {
        var existing = await _repository.GetEdgeAsync(fromNodeId, type, toNodeId);
        if (existing == null) return null;

        var from = await _repository.GetNodeAsync(fromNodeId) ?? new SemanticNode { Id = fromNodeId, Name = fromNodeId };
        var to = await _repository.GetNodeAsync(toNodeId) ?? new SemanticNode { Id = toNodeId, Name = toNodeId };
        return await ReinforceWithGeneralizationAsync(new EdgeUpsertRequest
        {
            From = from,
            To = to,
            Type = type,
            Scope = existing.Scope,
            Access = _engine.CreateAccess(signal, source),
            Source = source
        });
    }

    public async Task<SemanticResultReinforcement> ApplySemanticResultAsync(SemanticResult result, string sourceId, string rawText,
        double? reliability = null, DocumentRef? document = null, DateTime? saidAt = null)
    {
        var outcome = new SemanticResultReinforcement();
        var assertedIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var triple in result.Triples)
        {
            var from = ToNode(triple.ResolvedSubjectId, triple.Subject, triple.SubjectScope);
            var to = ToNode(triple.ResolvedObjectId, triple.Object, triple.ObjectScope);
            var edgeId = SemanticEdge.BuildId(from.Id, triple.Type, to.Id);

            // The same fact twice in one sentence is one assertion, not two
            if (!assertedIds.Add(edgeId)) continue;

            // Lexical facts (a cat is a kind of something) come from the lexicon, not from whoever happened to say the word
            var lexical = triple.Metadata.GetValueOrDefault("lexical") == "true";
            var source = new EdgeSource
            {
                SourceId = lexical ? LexiconSourceId : sourceId,
                RawText = rawText,
                Timestamp = saidAt ?? _clock.UtcNow,
                Reliability = lexical ? _config.SystemReliability : reliability,
                Provenance = triple.Provenance.WithDocument(document)
            };
            outcome.Asserted.Add(await AssertEdgeAsync(from, to, triple.Type, source, triple.Metadata));
        }

        // Co-occurrence: concepts mentioned together strengthen links they already had,
        // except the ones this sentence just asserted (already reinforced above).
        var participants = result.Triples
            .Where(t => !t.IsStoryEdge)
            .SelectMany(t => new[] { t.ResolvedSubjectId, t.ResolvedObjectId })
            .ToHashSet(StringComparer.Ordinal);

        var coOccurring = new SortedDictionary<string, SemanticEdge>(StringComparer.Ordinal);
        foreach (var nodeId in participants.OrderBy(id => id, StringComparer.Ordinal))
        {
            foreach (var edge in await _repository.GetEdgesForNodeAsync(nodeId))
            {
                if (participants.Contains(edge.FromNodeId) && participants.Contains(edge.ToNodeId)
                    && edge.FromNodeId != edge.ToNodeId && !assertedIds.Contains(edge.Id))
                {
                    coOccurring.TryAdd(edge.Id, edge);
                }
            }
        }

        foreach (var edge in coOccurring.Values)
        {
            var reinforced = await ReinforceExistingAsync(edge.FromNodeId, edge.Type, edge.ToNodeId,
                ReinforcementSignal.CoOccurrence, new EdgeSource { SourceId = sourceId, RawText = rawText, Timestamp = _clock.UtcNow });
            if (reinforced != null) outcome.CoOccurred.Add(reinforced);
        }

        return outcome;
    }

    /// <summary>
    /// Applies the access, then, for Instance edges, partially reinforces the Typical edge between the
    /// typicals of each end: (dog-42 HAS legs) -> (dog HAS legs) once dog-42 IS dog is known.
    /// IS edges are not generalized (dog-42 IS dog does not imply dog IS dog).
    /// </summary>
    private async Task<EdgeReinforcementResult> ReinforceWithGeneralizationAsync(EdgeUpsertRequest request)
    {
        var edge = await _repository.UpsertAndReinforceAsync(request);
        var result = new EdgeReinforcementResult { Edge = edge, Access = request.Access };

        if (edge.Scope != EdgeScope.Instance || edge.Type == "IS") return result;

        var fromTypicals = await _repository.GetTypicalsOfAsync(edge.FromNodeId);
        if (fromTypicals.Count == 0) return result;

        IReadOnlyList<string> toTypicals = request.To.Scope == EdgeScope.Instance
            ? await _repository.GetTypicalsOfAsync(edge.ToNodeId)
            : new[] { edge.ToNodeId };

        foreach (var fromTypical in fromTypicals)
        {
            foreach (var toTypical in toTypicals)
            {
                var generalized = await _repository.UpsertAndReinforceAsync(new EdgeUpsertRequest
                {
                    From = new SemanticNode { Id = fromTypical, Name = fromTypical, Scope = EdgeScope.Typical },
                    To = toTypical == request.To.Id
                        ? request.To
                        : new SemanticNode { Id = toTypical, Name = toTypical, Scope = EdgeScope.Typical },
                    Type = edge.Type,
                    Scope = EdgeScope.Typical,
                    Access = _engine.CreateGeneralizationAccess(edge.Id, request.Access),
                    Metadata = new Dictionary<string, string> { ["firstGeneralizedFrom"] = edge.Id }
                });
                result.GeneralizedEdges.Add(generalized);
            }
        }
        return result;
    }

    private static SemanticNode ToNode(string id, string name, EdgeScope scope) =>
        new() { Id = id, Name = name, Scope = scope };
}

namespace PrimeForge;

/// <summary>Answers questions directly from the reinforced edge graph.</summary>
public class QueryService : IQueryService
{
    private readonly ISemanticEdgeRepository _edgeRepo;
    private readonly ISpreadingActivationEngine _activation;
    private readonly ISemanticGraphService _semanticGraph;
    private readonly IReadingService _reading;
    private readonly IReinforcementEngine _engine;
    private readonly ReinforcementConfig _config;

    public QueryService(
        ISemanticEdgeRepository edgeRepo,
        ISpreadingActivationEngine activation,
        ISemanticGraphService semanticGraph,
        IReadingService reading,
        IReinforcementEngine engine,
        ReinforcementConfig? config = null)
    {
        _config = config ?? new ReinforcementConfig();
        _edgeRepo = edgeRepo;
        _activation = activation;
        _semanticGraph = semanticGraph;
        _reading = reading;
        _engine = engine;
    }

    public async Task<List<string>> GetHasAsync(string name) =>
        (await OutgoingAsync(SemanticNode.BuildId(name), "HAS")).Select(e => e.ToNodeId).ToList();

    public async Task<List<string>> GetDescriptorsAsync(string name) =>
        (await OutgoingAsync(SemanticNode.BuildId(name), "DESCRIPTOR")).Select(e => e.ToNodeId).ToList();

    /// <summary>Follows HAS to the person's hair (a referent like hair#d.3, or the kind "hair") and reads its descriptors.</summary>
    public async Task<string> GetHairColorAsync(string name)
    {
        foreach (var owned in await OutgoingAsync(SemanticNode.BuildId(name), "HAS"))
        {
            var node = await _edgeRepo.GetNodeAsync(owned.ToNodeId);
            if (node?.Name != "hair" && owned.ToNodeId != "hair") continue;
            var descriptors = await OutgoingAsync(owned.ToNodeId, "DESCRIPTOR");
            var colour = descriptors.Select(d => d.ToNodeId).FirstOrDefault(d => Lexicon.Adjectives.Contains(d));
            if (colour != null) return colour;
        }
        return "unknown";
    }

    public async Task<List<ProvenanceInfo>> GetProvenanceIsAsync(string subject, string complement)
    {
        var edge = await _edgeRepo.GetEdgeAsync(SemanticNode.BuildId(subject), "IS", SemanticNode.BuildId(complement));
        return edge?.Sources.Where(s => s.Provenance != null).Select(s => s.Provenance!).ToList() ?? new List<ProvenanceInfo>();
    }

    public async Task<List<string>> GetStoryInstancesAsync(string name) =>
        (await _edgeRepo.GetEdgesForNodeAsync(SemanticNode.BuildId(name)))
            .Where(e => e.FromNodeId.StartsWith("story:", StringComparison.Ordinal))
            .Select(e => e.FromNodeId)
            .Distinct()
            .ToList();

    public async Task<List<TripleFact>> GetFactsInStoryAsync(string storyInstanceId) =>
        (await _edgeRepo.GetEdgesForNodeAsync(storyInstanceId))
            .Select(e => new TripleFact
            {
                Type = e.Type, Subject = e.FromNodeId, SubjectId = e.FromNodeId, Object = e.ToNodeId, ObjectId = e.ToNodeId,
                Provenance = e.Sources.LastOrDefault()?.Provenance ?? new ProvenanceInfo()
            })
            .ToList();

    public async Task<GroundingPayload> BuildGroundingPayloadAsync(string storyInstanceId)
    {
        var facts = await GetFactsInStoryAsync(storyInstanceId);
        return new GroundingPayload
        {
            Facts = facts.Select(f => new FactWithProvenance { Fact = f, Provenance = f.Provenance }).ToList(),
            StoryInstance = storyInstanceId
        };
    }

    public Task<IReadOnlyList<EdgeFact>> GetKnowledgeAboutAsync(string name) =>
        _edgeRepo.GetKnowledgeAboutAsync(SemanticNode.BuildId(name));

    public Task<IReadOnlyList<EdgeFact>> GetStrongestAssociationsAsync(string name, int topN) =>
        _edgeRepo.GetStrongestAssociationsAsync(SemanticNode.BuildId(name), topN);

    public Task<IReadOnlyList<EdgeFact>> GetHighStrengthLowConfidenceAsync(double minRetrievalProbability, double maxConfidence, int limit) =>
        _edgeRepo.GetHighStrengthLowConfidenceAsync(minRetrievalProbability, maxConfidence, limit);

    public Task<IReadOnlyList<ActivatedNode>> ActivateAsync(IEnumerable<string> seedNames, int maxDepth, double threshold,
        IReadOnlyCollection<string>? edgeTypes) =>
        _activation.ActivateAsync(seedNames.Select(SemanticNode.BuildId), maxDepth, threshold, edgeTypes);

    public Task<EdgeReinforcementResult?> RecordSuccessfulUseAsync(string fromName, string type, string toName, string sourceId) =>
        _semanticGraph.ReinforceExistingAsync(SemanticNode.BuildId(fromName), type, SemanticNode.BuildId(toName),
            ReinforcementSignal.SuccessfulUse, new EdgeSource { SourceId = sourceId });

    public async Task<GroundingContext> BuildContextAsync(string text, int maxDepth = 2, double threshold = 0.01, int maxFacts = 25)
    {
        // A throwaway discourse: reading the prompt must not change the graph or any conversation's referents
        var reading = await _reading.CompileAsync(text, new DiscourseContext("context"));
        return await BuildContextAsync(reading.Sentences, maxDepth, threshold, maxFacts);
    }

    public async Task<GroundingContext> BuildContextAsync(IReadOnlyList<SentenceReading> sentences, int maxDepth = 2, double threshold = 0.01,
        int maxFacts = 25)
    {
        var seeds = new List<string>();
        foreach (var id in sentences
                     .SelectMany(s => s.Result.Triples.Where(t => !t.IsStoryEdge))
                     .SelectMany(t => new[] { t.ResolvedSubjectId, t.ResolvedObjectId })
                     .Where(id => !id.StartsWith("story:", StringComparison.Ordinal))
                     .Distinct()
                     .OrderBy(id => id, StringComparer.Ordinal))
        {
            // Someone or something the text only now introduces has nothing to recall
            if (await _edgeRepo.GetNodeAsync(id) != null || (await _edgeRepo.GetEdgesForNodeAsync(id)).Count > 0) seeds.Add(id);
        }

        var activated = await _activation.ActivateAsync(seeds, maxDepth, threshold);
        var context = new GroundingContext { Seeds = seeds, Activated = activated.Take(maxFacts).ToList() };

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var nodeId in seeds.Concat(activated.Select(a => a.NodeId)))
        {
            foreach (var fact in await _edgeRepo.GetKnowledgeAboutAsync(nodeId))
            {
                if (fact.Edge.FromNodeId.StartsWith("story:", StringComparison.Ordinal) || !seen.Add(fact.Edge.Id)) continue;
                var (from, to) = (await NameAsync(fact.Edge.FromNodeId), await NameAsync(fact.Edge.ToNodeId));
                // "IS: {hair, hair}" only types a referent by its own noun
                if (fact.Edge.Type == "IS" && from == to) continue;
                context.Facts.Add(new GroundedFact
                {
                    Line = $"{fact.Edge.Type}: {{{from}, {to}}}",
                    EdgeId = fact.Edge.Id,
                    Confidence = fact.Edge.Confidence,
                    Strength = fact.RetrievalProbability,
                    When = FactTimeline.Describe(fact.Edge, await FactHistory.LoadAsync(fact.Edge.FromNodeId, _edgeRepo.GetEdgesForNodeAsync), Weak),
                    Sources = fact.Edge.Sources.Select(s => s.SourceId).Distinct().ToList()
                });
            }
        }
        context.Facts = context.Facts
            .OrderByDescending(f => f.Confidence * f.Strength)
            .ThenBy(f => f.EdgeId, StringComparer.Ordinal)
            .Take(maxFacts)
            .ToList();
        return context;
    }

    /// <summary>A referent's name ("hair", not hair#demo.1; a story by its event, "bark"), for lines a reader or an LLM sees.</summary>
    private async Task<string> NameAsync(string nodeId)
    {
        var name = (await _edgeRepo.GetNodeAsync(nodeId))?.Name is { Length: > 0 } stored ? stored : nodeId;
        return name.StartsWith("story:", StringComparison.Ordinal) && name.Length > 6 ? name[6..] : await Identities.LabelAsync(_edgeRepo, nodeId, name);
    }

    /// <summary>What is so now: a car that was sold is not listed as had.</summary>
    private async Task<List<SemanticEdge>> OutgoingAsync(string nodeId, string type)
    {
        var history = await FactHistory.LoadAsync(nodeId, _edgeRepo.GetEdgesForNodeAsync);
        return history.Edges.Where(e => e.FromNodeId == nodeId && e.Type == type && FactTimeline.Bears(e, history, TimeLens.Present, Weak)).ToList();
    }

    private bool Weak(SemanticEdge edge) => edge.Confidence < _config.DecidingReliability
        || edge.Metadata.GetValueOrDefault(ReviewService.ReviewKey) == ReviewService.Overruled;
}

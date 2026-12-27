namespace PrimeForge;

/// <summary>A person says what was meant: the facts that follow are written, and those of an earlier choice are withdrawn.</summary>
public class InterpretationService
{
    private readonly InterpretationStore _store;
    private readonly ISemanticGraphService _graph;
    private readonly ISemanticEdgeRepository _repository;
    private readonly IClock _clock;
    private readonly DiscourseStore? _discourses;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public InterpretationService(InterpretationStore store, ISemanticGraphService graph, ISemanticEdgeRepository repository, IClock clock, DiscourseStore? discourses = null)
    {
        _discourses = discourses;
        _store = store;
        _graph = graph;
        _repository = repository;
        _clock = clock;
    }

    public IReadOnlyList<Interpretation> List(bool openOnly = true) => openOnly ? _store.Open() : _store.All();

    /// <param name="optionId">The reading meant; null takes an earlier choice back and leaves it open.</param>
    public async Task<Interpretation> ResolveAsync(string interpretationId, string choiceId, string? optionId, string by)
    {
        await _oneAtATime.WaitAsync();
        try
        {
            return await ApplyAsync(interpretationId, choiceId, optionId, by, followed: false);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private async Task<Interpretation> ApplyAsync(string interpretationId, string choiceId, string? optionId, string by, bool followed)
    {
        var item = _store.Find(interpretationId) ?? throw new ArgumentException($"No interpretation '{interpretationId}'.");
        if (item.TooMany) throw new ArgumentException("This sentence has too many readings to choose from. Say it again in simpler sentences.");
        var choice = item.Choices.FirstOrDefault(c => c.Id == choiceId) ?? throw new ArgumentException($"The sentence has no choice '{choiceId}'.");
        if (optionId != null && choice.Options.All(o => o.Id != optionId)) throw new ArgumentException($"'{optionId}' is not one of the options for “{choice.Words}”.");

        var before = (choice.Chosen, choice.Status, choice.By, choice.At);
        (choice.Status, choice.By, choice.At) = optionId == null ? (ChoiceStatuses.Open, null, null) : (ChoiceStatuses.Person, by, (DateTime?)_clock.UtcNow);
        if (optionId != null) choice.Chosen = optionId;
        if (item.Possible.Count == 0)
        {
            (choice.Chosen, choice.Status, choice.By, choice.At) = before;
            throw new ArgumentException("No reading of the sentence fits this together with the choices already made.");
        }

        var facts = Interpretation.Common(item.Possible.Select(v => v.Facts).ToList());
        var ids = facts.Select(EdgeId).ToHashSet(StringComparer.Ordinal);
        foreach (var edgeId in item.Written.Where(id => !ids.Contains(id)).ToList())
        {
            await WithdrawAsync(edgeId, item.Id);
            item.Written.Remove(edgeId);
        }

        var fresh = facts.Where(f => !item.Written.Contains(EdgeId(f))).ToList();
        if (fresh.Count > 0)
        {
            foreach (var fact in fresh) (fact.Provenance.InterpretationId, fact.Provenance.ChosenBy) = (item.Id, by);
            await _graph.ApplySemanticResultAsync(new SemanticResult { Triples = fresh }, item.SourceId, item.Sentence, item.Reliability, item.Document, item.RecordedAt);
            item.Written.AddRange(fresh.Select(EdgeId).Distinct());
        }
        choice.Followed = followed && optionId != null;
        _store.Save(item);

        // The next "he" or "Dustin" meant whom this one did: one answer settles them all
        var key = $"{item.Id}|{choice.Id}";
        if (optionId != null && item.Id.LastIndexOf(".s", StringComparison.Ordinal) is > 0 and var at)
            _discourses?.ByDiscourseId(item.Id[..at])?.Settle(key, optionId, choice.TextOf(optionId));
        foreach (var next in _store.All().Where(i => i.Id != item.Id && !i.TooMany))
        {
            foreach (var follower in next.Choices.Where(c => c.Follows == key && (c.Status == ChoiceStatuses.Open || c.Followed)).ToList())
            {
                if (optionId == null ? !follower.Followed : follower.Options.All(o => o.Id != optionId)) continue;
                await ApplyAsync(next.Id, follower.Id, optionId, by, followed: true);
            }
        }
        return item;
    }

    private static string EdgeId(TripleFact t) => SemanticEdge.BuildId(t.ResolvedSubjectId, t.Type, t.ResolvedObjectId);

    /// <summary>Takes back only what this interpretation put there; anyone else who said it still has.</summary>
    private async Task WithdrawAsync(string edgeId, string interpretationId)
    {
        if (await _repository.GetEdgeByIdAsync(edgeId) is not { } edge) return;
        var kept = edge.Sources.Where(s => s.Provenance?.InterpretationId != interpretationId).ToList();
        if (kept.Count == edge.Sources.Count) return;
        if (kept.Count == 0) await _repository.DeleteEdgeAsync(edgeId);
        else await _repository.ReviseAsync(edgeId, kept, edge.Metadata);
    }
}

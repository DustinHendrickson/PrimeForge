using System.Collections.Concurrent;

namespace PrimeForge;

/// <summary>Something for a person to look at: a sentence that disagreed with memory, a source that conflicts with another.</summary>
public class ReviewItem
{
    public string Id { get; set; } = string.Empty;

    /// <summary>disputed: a source said something memory holds the opposite of.</summary>
    public string Kind { get; set; } = "disputed";
    public string Sentence { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string? DocumentId { get; set; }
    public string? DocumentTitle { get; set; }
    public string? DocumentUrl { get; set; }

    /// <summary>What memory said about it.</summary>
    public string? Note { get; set; }
    public List<string> Facts { get; set; } = new();
    public List<string> EdgeIds { get; set; } = new();
    public DateTime CreatedAt { get; set; }
    public bool Resolved { get; set; }
}

/// <summary>An open item as the Review tab shows it: the facts it added and what memory held against them, read from the graph.</summary>
public class ReviewItemView : ReviewItem
{
    public List<MemoryFact> Added { get; set; } = new();
    public List<MemoryFact> Held { get; set; } = new();

    public ReviewItemView() { }

    public ReviewItemView(ReviewItem item)
    {
        (Id, Kind, Sentence, SourceId, Note) = (item.Id, item.Kind, item.Sentence, item.SourceId, item.Note);
        (DocumentId, DocumentTitle, DocumentUrl) = (item.DocumentId, item.DocumentTitle, item.DocumentUrl);
        (Facts, EdgeIds, CreatedAt, Resolved) = (item.Facts, item.EdgeIds, item.CreatedAt, item.Resolved);
    }
}

public class ReviewQueue
{
    private readonly ConcurrentDictionary<string, ReviewItem> _items = new(StringComparer.Ordinal);
    private readonly IClock _clock;
    private int _counter;

    public ReviewQueue(IClock clock) => _clock = clock;

    public ReviewItem Add(ReviewItem item)
    {
        item.Id = $"r{Interlocked.Increment(ref _counter)}";
        item.CreatedAt = _clock.UtcNow;
        _items[item.Id] = item;
        return item;
    }

    public IReadOnlyList<ReviewItem> Open() => _items.Values.Where(i => !i.Resolved).OrderBy(i => i.CreatedAt).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();

    public bool Resolve(string id)
    {
        if (!_items.TryGetValue(id, out var item)) return false;
        item.Resolved = true;
        return true;
    }

    /// <summary>A verdict on a fact settles every open item that wrote it.</summary>
    public void ResolveEdge(string edgeId)
    {
        foreach (var item in _items.Values.Where(i => i.EdgeIds.Contains(edgeId))) item.Resolved = true;
    }

    public void Clear() => _items.Clear();
}

/// <summary>A fact a reviewer said was misread: the sentence did not say it. Kept as a regression example for script authors.</summary>
public class Misread
{
    public string Fact { get; set; } = string.Empty;
    public List<string> Sentences { get; set; } = new();
    public List<string> Scripts { get; set; } = new();
    public List<string> Documents { get; set; } = new();
    public string Reviewer { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime At { get; set; }
}

public class ReviewRequest
{
    public string EdgeId { get; set; } = string.Empty;

    /// <summary>Who is reviewing; their verdicts are written as source reviewer:{name}.</summary>
    public string? Reviewer { get; set; }
    public string? Note { get; set; }
}

public class ReviewResult
{
    public string EdgeId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    /// <summary>The fact after the review (null when it was removed).</summary>
    public MemoryFact? Fact { get; set; }

    /// <summary>Overrule: the opposite fact the reviewer asserted.</summary>
    public MemoryFact? Opposite { get; set; }
}

/// <summary>
/// How a person keeps memory honest. Every verdict is itself evidence with a name on it, written at the reviewer's
/// reliability, so it can be seen, weighed and undone:
/// <list type="bullet">
/// <item>Confirm: the reviewer vouches for the fact (a strong extra witness).</item>
/// <item>Overrule: the fact is wrong. It stays on record, marked overruled, and never decides an answer while anything
/// else bears on the question; the reviewer's opposite claim is written beside it.</item>
/// <item>Misread: the source never said it (the reader got the sentence wrong). Its support is withdrawn; with none
/// left the fact is removed. The sentence is kept as a regression example for the Prime Scripts.</item>
/// <item>Teach: new sentences from the reviewer, checked against memory like a user's.</item>
/// <item>Re-weigh a source: every claim it made takes the new reliability.</item>
/// </list>
/// </summary>
public class ReviewService
{
    public const string ReviewKey = "review";
    public const string Overruled = "overruled";
    public const string Confirmed = "confirmed";

    /// <summary>Links between an overruled fact and what the reviewer wrote in its place, so the verdict can be undone.</summary>
    private const string ReviewOpposite = "reviewOpposite";
    private const string ReviewStories = "reviewStories";
    private const string ReviewOf = "reviewOf";

    private static readonly string[] ReviewKeys = { ReviewKey, "reviewedBy", "reviewedAt", "reviewNote", ReviewOpposite, ReviewStories, ReviewOf };

    private readonly ISemanticEdgeRepository _repository;
    private readonly ISemanticGraphService _graph;
    private readonly ISidecarService _sidecar;
    private readonly ReviewQueue _queue;
    private readonly SourceCatalog _catalog;
    private readonly ReinforcementConfig _config;
    private readonly IClock _clock;
    private readonly ConcurrentQueue<Misread> _misreads = new();

    public ReviewService(ISemanticEdgeRepository repository, ISemanticGraphService graph, ISidecarService sidecar, ReviewQueue queue,
        SourceCatalog catalog, ReinforcementConfig config, IClock clock)
    {
        _repository = repository;
        _graph = graph;
        _sidecar = sidecar;
        _queue = queue;
        _catalog = catalog;
        _config = config;
        _clock = clock;
    }

    public ReviewQueue Queue => _queue;

    public IReadOnlyList<Misread> Misreads() => _misreads.Reverse().ToList();

    public static string ReviewerId(string? name)
    {
        var slug = SourceCatalog.Slug(name ?? string.Empty);
        return slug.Length == 0 ? "reviewer" : $"reviewer:{slug}";
    }

    public async Task<ReviewResult> ConfirmAsync(ReviewRequest request)
    {
        var edge = await FactAsync(request.EdgeId);
        var reviewer = ReviewerId(request.Reviewer);
        var text = $"Confirmed by {reviewer}{Suffix(request.Note)}";
        await AssertAsync(edge.FromNodeId, edge.Type, edge.ToNodeId, reviewer, text);
        // The story it was read with answers "did it happen?" questions: it is vouched for too
        foreach (var story in await StoriesOfAsync(edge))
        {
            foreach (var part in story.Parts.Append(story.Event).OfType<SemanticEdge>().DistinctBy(e => e.Id))
            {
                await AssertAsync(part.FromNodeId, part.Type, part.ToNodeId, reviewer, text);
                await SetReviewAsync(part.Id, Confirmed, reviewer, request.Note);
            }
        }
        var confirmed = await SetReviewAsync(edge.Id, Confirmed, reviewer, request.Note);
        _queue.ResolveEdge(edge.Id);
        return new ReviewResult
        {
            EdgeId = edge.Id, Action = "confirm", Fact = await ViewAsync(confirmed),
            Message = $"Confirmed. Confidence {edge.Confidence:0.00} → {confirmed!.Confidence:0.00}."
        };
    }

    public async Task<ReviewResult> OverruleAsync(ReviewRequest request)
    {
        var edge = await FactAsync(request.EdgeId);
        var reviewer = ReviewerId(request.Reviewer);
        var text = $"Overruled by {reviewer}{Suffix(request.Note)}";

        // The story it was read with is overruled where it says this, and the reviewer's version of it is told beside it
        var oppositeTo = edge.ToNodeId;
        var told = new List<string>();
        foreach (var story in await StoriesOfAsync(edge))
        {
            foreach (var part in story.Parts) await SetReviewAsync(part.Id, Overruled, reviewer, request.Note);
            if (await TellOppositeAsync(story, reviewer, text, request.Note) is not { } clone) continue;
            told.Add(clone);
            if (story.Id == edge.ToNodeId) oppositeTo = clone;
        }

        var written = await AssertAsync(edge.FromNodeId, RelationType.Opposite(edge.Type), oppositeTo, reviewer, text);
        await SetReviewAsync(written.Id, Confirmed, reviewer, request.Note, new Dictionary<string, string> { [ReviewOf] = edge.Id });
        var overruled = await SetReviewAsync(edge.Id, Overruled, reviewer, request.Note,
            new Dictionary<string, string> { [ReviewOpposite] = written.Id, [ReviewStories] = string.Join(",", told) });
        _queue.ResolveEdge(edge.Id);
        return new ReviewResult
        {
            EdgeId = edge.Id, Action = "overrule", Fact = await ViewAsync(overruled), Opposite = await ViewAsync(await _repository.GetEdgeByIdAsync(written.Id)),
            Message = "Overruled: it stays on record but no longer decides answers, and the opposite is now held at the reviewer's confidence."
        };
    }

    public async Task<ReviewResult> MisreadAsync(ReviewRequest request)
    {
        var edge = await FactAsync(request.EdgeId);
        var reviewer = ReviewerId(request.Reviewer);
        var kept = edge.Sources.Where(IsReviewer).ToList();
        var withdrawn = edge.Sources.Except(kept).ToList();
        // What the story says of it was misread too ("penguin can fly": the whole story; "eat fish": its link to fish)
        foreach (var story in await StoriesOfAsync(edge)) await WithdrawAsync(story.Parts, reviewer);
        _misreads.Enqueue(new Misread
        {
            Fact = Line(edge),
            Sentences = withdrawn.Select(s => s.RawText).Where(t => t.Length > 0).Distinct().ToList(),
            Scripts = withdrawn.Select(s => s.Provenance?.ScriptId).OfType<string>().Where(s => s.Length > 0).Distinct().ToList(),
            Documents = withdrawn.Select(s => s.Provenance?.DocumentTitle).OfType<string>().Distinct().ToList(),
            Reviewer = reviewer, Note = request.Note, At = _clock.UtcNow
        });
        _queue.ResolveEdge(edge.Id);

        if (kept.Count == 0)
        {
            await _repository.DeleteEdgeAsync(edge.Id);
            return new ReviewResult { EdgeId = edge.Id, Action = "misread", Message = "Removed: no source is left that really says it. The sentence is kept as a misread example in Scripts." };
        }
        var metadata = new Dictionary<string, string>(edge.Metadata) { [ReviewKey] = "misread", ["reviewedBy"] = reviewer };
        var revised = await _repository.ReviseAsync(edge.Id, kept, metadata);
        return new ReviewResult { EdgeId = edge.Id, Action = "misread", Fact = await ViewAsync(revised), Message = "The misread support is withdrawn; the reviewer's own claim stays." };
    }

    /// <summary>
    /// Takes back a verdict (or a reviewer's own claim): the reviewer's evidence is removed everywhere the verdict wrote
    /// it, and the fact stands as its sources left it. Undoing the opposite an overrule wrote undoes the overrule.
    /// </summary>
    public async Task<ReviewResult> RetractAsync(ReviewRequest request)
    {
        var edge = await FactAsync(request.EdgeId);
        if (edge.Metadata.GetValueOrDefault(ReviewOf) is { } original && await _repository.GetEdgeByIdAsync(original) != null)
            return await RetractAsync(new ReviewRequest { EdgeId = original, Reviewer = request.Reviewer, Note = request.Note });

        var verdict = edge.Metadata.GetValueOrDefault(ReviewKey);
        var by = edge.Metadata.GetValueOrDefault("reviewedBy") ?? ReviewerId(request.Reviewer);
        if (verdict == "misread") throw new ArgumentException("A misread cannot be undone here: read the source again to restore what it said.");
        if (verdict == null && edge.Sources.All(s => s.SourceId != by)) throw new ArgumentException("Nothing to undo: no reviewer has judged or stated this fact.");

        foreach (var story in await StoriesOfAsync(edge))
            foreach (var part in story.Parts.Append(story.Event).OfType<SemanticEdge>().DistinctBy(e => e.Id))
                await TakeBackAsync(part.Id, by);
        if (edge.Metadata.GetValueOrDefault(ReviewOpposite) is { Length: > 0 } opposite) await TakeBackAsync(opposite, by);
        foreach (var storyId in (edge.Metadata.GetValueOrDefault(ReviewStories) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
            foreach (var part in (await _repository.GetEdgesForNodeAsync(storyId)).Where(e => e.FromNodeId == storyId).ToList())
                await TakeBackAsync(part.Id, by);

        var after = await TakeBackAsync(edge.Id, by);
        return new ReviewResult
        {
            EdgeId = edge.Id, Action = "retract", Fact = await ViewAsync(after),
            Message = after == null
                ? "Undone. Only the reviewer had said it, so it is gone."
                : $"Undone. It stands as its sources left it (confidence {after.Confidence:0.00})."
        };
    }

    /// <summary>Open items with their facts as memory holds them now, however large memory is.</summary>
    public async Task<List<ReviewItemView>> QueueAsync()
    {
        var views = new List<ReviewItemView>();
        foreach (var item in _queue.Open())
        {
            var view = new ReviewItemView(item);
            foreach (var edgeId in item.EdgeIds)
            {
                var edge = await _repository.GetEdgeByIdAsync(edgeId);
                if (edge == null || IsStory(edge.FromNodeId) || await ViewAsync(edge) is not { Background: false } fact) continue;
                if (fact.Type == "IS" && fact.From == fact.To) continue;
                view.Added.Add(fact);

                // What memory held: the opposite relation between the same things (the kind, for an individual read here)
                var opposite = RelationType.Opposite(edge.Type);
                foreach (var nodeId in new[] { edge.FromNodeId, SemanticNode.BuildId(fact.From) }.Distinct())
                foreach (var other in await _repository.GetEdgesForNodeAsync(nodeId))
                {
                    if (other.FromNodeId != nodeId || other.Type != opposite || view.Held.Any(h => h.EdgeId == other.Id)) continue;
                    if (await ViewAsync(other) is { } held && held.To == fact.To) view.Held.Add(held);
                }
            }
            views.Add(view);
        }
        return views;
    }

    /// <summary>A reviewer's sentences, read like a user's turn (checked against memory, then remembered) at the reviewer's reliability.</summary>
    public Task<TurnResult> TeachAsync(string text, string? reviewerName) => _sidecar.ReadUserTurnAsync(new TurnRequest
    {
        Text = text,
        ConversationId = "review:" + ReviewerId(reviewerName),
        SourceId = ReviewerId(reviewerName),
        AddresseeId = "primeforge",
        Reliability = _config.ReviewerReliability
    });

    /// <summary>
    /// Changes how far a source is trusted, everywhere: returns how many facts it touched. Sources of one origin are one
    /// witness, so they are re-weighed together (Wikijunior with Simple English Wikipedia).
    /// </summary>
    public async Task<int> SetSourceReliabilityAsync(string sourceId, double reliability)
    {
        if (reliability is < 0 or > 1) throw new ArgumentException("Reliability is between 0 and 1.");
        var source = _catalog.Find(sourceId) ?? throw new ArgumentException($"Unknown source '{sourceId}'.");
        foreach (var same in _catalog.All().Where(s => s.WitnessId == source.WitnessId))
        {
            same.Reliability = reliability;
            _catalog.Save(same);
        }
        return await _repository.SetSourceReliabilityAsync(source.WitnessId, reliability);
    }

    // ------------------------------------------------------------------ stories

    /// <summary>
    /// A story a fact was read with. Questions about events ("can penguins fly?") are answered from stories, so a review
    /// reaches them: <see cref="Parts"/> are the story's edges that say what the fact says (all of a story the fact points
    /// at; otherwise its links to the fact's two ends).
    /// </summary>
    private sealed record Story(string Id, SemanticEdge? Event, List<SemanticEdge> Parts, bool Whole);

    private static bool IsStory(string id) => id.StartsWith("story:", StringComparison.Ordinal);

    private static bool IsReviewer(EdgeSource source) => source.SourceId.StartsWith("reviewer", StringComparison.Ordinal);

    private async Task<List<Story>> StoriesOfAsync(SemanticEdge edge)
    {
        var stories = new List<Story>();
        if (IsStory(edge.ToNodeId))
        {
            var all = (await _repository.GetEdgesForNodeAsync(edge.ToNodeId)).Where(e => e.FromNodeId == edge.ToNodeId).ToList();
            stories.Add(new Story(edge.ToNodeId, all.FirstOrDefault(e => e.Type == "EVENT"), all, Whole: true));
            return stories;
        }

        // Stories told by the sentences the fact was read from, with the fact's subject and object in them
        var sentences = edge.Sources.Select(s => s.Provenance?.SentenceId).OfType<string>().Where(s => s.Length > 0).ToHashSet(StringComparer.Ordinal);
        if (sentences.Count == 0) return stories;
        var candidates = (await _repository.GetEdgesForNodeAsync(edge.FromNodeId))
            .Where(e => IsStory(e.FromNodeId) && e.ToNodeId == edge.FromNodeId)
            .Select(e => e.FromNodeId)
            .Where(id => sentences.Any(s => id == "story:" + s || id.StartsWith("story:" + s + ".", StringComparison.Ordinal)))
            .Distinct();
        foreach (var id in candidates)
        {
            var all = (await _repository.GetEdgesForNodeAsync(id)).Where(e => e.FromNodeId == id).ToList();
            var toObject = all.Where(e => e.Type != "EVENT" && e.ToNodeId == edge.ToNodeId).ToList();
            if (toObject.Count == 0) continue;
            stories.Add(new Story(id, all.FirstOrDefault(e => e.Type == "EVENT"), toObject, Whole: false));
        }
        return stories;
    }

    /// <summary>Tells the story the other way round, as the reviewer: its event negated (or no longer negated), with the same roles.</summary>
    private async Task<string?> TellOppositeAsync(Story story, string reviewer, string text, string? note)
    {
        if (story.Event == null) return null;
        var id = $"story:review:{Guid.NewGuid():N}"[..26];
        var name = (await _repository.GetNodeAsync(story.Id))?.Name ?? story.Event.ToNodeId;
        var roles = (await _repository.GetEdgesForNodeAsync(story.Id))
            .Where(e => e.FromNodeId == story.Id && e.Type != "EVENT" && (story.Whole || story.Parts.Any(p => p.Id == e.Id) || e.Type == "ACTOR"))
            .ToList();

        var written = await AssertAsync(id, "EVENT", story.Event.ToNodeId, reviewer, text, name);
        var metadata = new Dictionary<string, string>(story.Event.Metadata);
        var operators = (metadata.GetValueOrDefault("operators") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (operators.FirstOrDefault() == "NOT") operators.RemoveAt(0);
        else operators.Insert(0, "NOT");
        metadata["operators"] = string.Join(",", operators);
        if (operators.Contains("NOT")) metadata["polarity"] = "negative";
        else metadata.Remove("polarity");
        metadata[ReviewKey] = Confirmed;
        metadata["reviewedBy"] = reviewer;
        metadata["reviewedAt"] = _clock.UtcNow.ToString("O");
        if (note != null) metadata["reviewNote"] = note;
        await _repository.ReviseAsync(written.Id, written.Sources, metadata);

        foreach (var role in roles) await AssertAsync(id, role.Type, role.ToNodeId, reviewer, text);
        return id;
    }

    /// <summary>Takes the reader's support away from story edges; one with no reviewer behind it is removed.</summary>
    private async Task WithdrawAsync(IEnumerable<SemanticEdge> edges, string reviewer)
    {
        foreach (var edge in edges)
        {
            var kept = edge.Sources.Where(IsReviewer).ToList();
            if (kept.Count == 0)
            {
                await _repository.DeleteEdgeAsync(edge.Id);
                continue;
            }
            var metadata = new Dictionary<string, string>(edge.Metadata) { [ReviewKey] = "misread", ["reviewedBy"] = reviewer };
            await _repository.ReviseAsync(edge.Id, kept, metadata);
        }
    }

    /// <summary>Removes one reviewer's evidence and verdict from an edge; with nothing else behind it, the edge goes.</summary>
    private async Task<SemanticEdge?> TakeBackAsync(string edgeId, string by)
    {
        var edge = await _repository.GetEdgeByIdAsync(edgeId);
        if (edge == null) return null;
        var sources = edge.Sources.Where(s => s.SourceId != by).ToList();
        if (sources.Count == 0)
        {
            await _repository.DeleteEdgeAsync(edge.Id);
            return null;
        }
        var metadata = new Dictionary<string, string>(edge.Metadata);
        if (metadata.GetValueOrDefault("reviewedBy") == by)
            foreach (var key in ReviewKeys) metadata.Remove(key);
        return await _repository.ReviseAsync(edge.Id, sources, metadata);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<SemanticEdge> FactAsync(string edgeId)
    {
        var edge = await _repository.GetEdgeByIdAsync(edgeId) ?? throw new KeyNotFoundException($"No fact '{edgeId}'.");
        if (edge.FromNodeId.StartsWith("story:", StringComparison.Ordinal)) throw new ArgumentException("Story links are bookkeeping: review the facts they support.");
        return edge;
    }

    private async Task<SemanticEdge> AssertAsync(string fromId, string type, string toId, string reviewer, string text, string? fromName = null)
    {
        // Confirming "Dustin had a car" confirms that he had it, not that he has it
        var confirmed = (await _repository.GetEdgeAsync(fromId, type, toId))?.Sources.LastOrDefault(s => !IsReviewer(s))?.Provenance?.When;
        var from = await _repository.GetNodeAsync(fromId) ?? new SemanticNode { Id = fromId, Name = fromName ?? fromId };
        var to = await _repository.GetNodeAsync(toId) ?? new SemanticNode { Id = toId, Name = toId };
        var result = await _graph.AssertEdgeAsync(from, to, type, new EdgeSource
        {
            SourceId = reviewer, RawText = text, Timestamp = _clock.UtcNow, Reliability = _config.ReviewerReliability,
            Provenance = new ProvenanceInfo { ScriptId = "review", Timestamp = _clock.UtcNow, When = confirmed }
        });
        return result.Edge;
    }

    private async Task<SemanticEdge?> SetReviewAsync(string edgeId, string verdict, string reviewer, string? note,
        IReadOnlyDictionary<string, string>? links = null)
    {
        var edge = await _repository.GetEdgeByIdAsync(edgeId);
        if (edge == null) return null;
        var metadata = new Dictionary<string, string>(edge.Metadata)
        {
            [ReviewKey] = verdict,
            ["reviewedBy"] = reviewer,
            ["reviewedAt"] = _clock.UtcNow.ToString("O")
        };
        if (note != null) metadata["reviewNote"] = note;
        else metadata.Remove("reviewNote");
        foreach (var (key, value) in links ?? new Dictionary<string, string>())
        {
            if (value.Length > 0) metadata[key] = value;
            else metadata.Remove(key);
        }
        return await _repository.ReviseAsync(edgeId, edge.Sources, metadata);
    }

    private async Task<MemoryFact?> ViewAsync(SemanticEdge? edge)
    {
        if (edge == null) return null;
        // Named as the memory panel names them: a story by its event ("fly")
        async Task<string> Name(string id)
        {
            var name = (await _repository.GetNodeAsync(id))?.Name ?? id;
            return IsStory(name) && name.Length > 6 ? name[6..] : name;
        }
        return ChatService.ToMemoryFact(edge, await Name(edge.FromNodeId), await Name(edge.ToNodeId), strength: 0);
    }

    private static string Line(SemanticEdge edge) => $"{edge.Type}: {{{edge.FromNodeId}, {edge.ToNodeId}}}";

    private static string Suffix(string? note) => string.IsNullOrWhiteSpace(note) ? string.Empty : $": {note.Trim()}";
}

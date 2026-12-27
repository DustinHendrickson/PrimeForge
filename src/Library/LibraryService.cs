using System.Collections.Concurrent;
using System.Text.Json;

namespace PrimeForge;

public class DocumentRequest
{
    /// <summary>A source from the catalog (GET /api/library/sources).</summary>
    public string SourceId { get; set; } = "pasted";
    public string Title { get; set; } = string.Empty;
    public string? Url { get; set; }
    public string Text { get; set; } = string.Empty;

    /// <summary>strict (default), normal or lenient. See ReadingStrictness.</summary>
    public string Strictness { get; set; } = "strict";

    /// <summary>Read at most this many sentences (long articles).</summary>
    public int MaxSentences { get; set; } = 400;
}

/// <summary>What happened to each sentence of a document.</summary>
public static class SentenceOutcomes
{
    /// <summary>New to memory: written from this source.</summary>
    public const string Learned = "learned";
    /// <summary>Memory already held it: written again, so a new source adds confidence and every reading adds strength.</summary>
    public const string Known = "known";
    /// <summary>Memory holds the opposite (or is split): written, and put in the review queue.</summary>
    public const string Disputed = "disputed";
    /// <summary>Not understood well enough to learn from: see Reason. Nothing written.</summary>
    public const string NotUnderstood = "not-understood";
    /// <summary>A question or instruction: nothing to learn.</summary>
    public const string Skipped = "skipped";
}

public class DocumentSentence
{
    public int Index { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Outcome { get; set; } = SentenceOutcomes.Skipped;
    public string? Reason { get; set; }
    public string? Detail { get; set; }
    public string? Explanation { get; set; }

    /// <summary>The facts the sentence states (or would have stated), as Prime Story Storage.</summary>
    public List<string> Facts { get; set; } = new();

    /// <summary>What memory said before the sentence was written.</summary>
    public string? Check { get; set; }
    public List<string> EdgeIds { get; set; } = new();

    /// <summary>Set when the sentence can be read more than one way: Facts are then only what every reading says.</summary>
    public UnclearSentence? Unclear { get; set; }
}

public class DocumentSummary
{
    public int Sentences { get; set; }
    public int Learned { get; set; }
    public int Known { get; set; }
    public int Disputed { get; set; }
    public int NotUnderstood { get; set; }
    public int Skipped { get; set; }
    public int FactsWritten { get; set; }
}

public class DocumentReport
{
    public string Id { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Url { get; set; }
    public string? License { get; set; }
    public string Strictness { get; set; } = "strict";
    public DateTime ReadAt { get; set; }
    public DocumentSummary Summary { get; set; } = new();
    public List<DocumentSentence> Sentences { get; set; } = new();
}

/// <summary>A sentence the reader could not use, grouped with others for the same reason: where the next scripts should go.</summary>
public class ReadingGap
{
    public string Reason { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public int Count { get; set; }
    public List<string> Examples { get; set; } = new();
}

/// <summary>
/// Reads documents from vetted sources into memory, a sentence at a time: what it understands is checked against memory
/// and written with the document on record; what it does not is reported as a reading gap instead of being guessed at.
/// Disputed sentences go to the review queue.
/// </summary>
public class LibraryService
{
    private readonly IReadingService _reading;
    private readonly IQuestionAnswerer _answerer;
    private readonly IPrimeScriptRepository _scripts;
    private readonly SourceCatalog _catalog;
    private readonly ReviewQueue _queue;
    private readonly IClock _clock;
    private readonly ConcurrentDictionary<string, DocumentReport> _documents = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private int _counter;

    private readonly IdentityService? _identities;

    public LibraryService(IReadingService reading, IQuestionAnswerer answerer, IPrimeScriptRepository scripts, SourceCatalog catalog,
        ReviewQueue queue, IClock clock, IdentityService? identities = null)
    {
        _identities = identities;
        _reading = reading;
        _answerer = answerer;
        _scripts = scripts;
        _catalog = catalog;
        _queue = queue;
        _clock = clock;
    }

    public SourceCatalog Catalog => _catalog;

    public static ReadingStrictness ParseStrictness(string? value) => (value ?? "strict").ToLowerInvariant() switch
    {
        "strict" => ReadingStrictness.Strict,
        "normal" => ReadingStrictness.Normal,
        "lenient" => ReadingStrictness.Lenient,
        _ => throw new ArgumentException($"Unknown strictness '{value}': use strict, normal or lenient.")
    };

    /// <summary>A verb PrimeForge has a meaning for: the lexicon's, or one a molecule defines.</summary>
    public bool KnowsVerb(string lemma) =>
        Lexicon.IsKnownVerbLemma(lemma) || _scripts.GetAllMolecules().Any(m => m.Verbs.Contains(lemma, StringComparer.OrdinalIgnoreCase));

    /// <summary>Compiles a sentence (or a few) without writing anything and says what the reader would do with each.</summary>
    public List<(SentenceReading Sentence, ReadingGate.Verdict Verdict)> Try(string text, ReadingStrictness strictness, string? topic = null)
    {
        var reading = _reading.Compile(text, new DiscourseContext("try", "reader"));
        var topics = ReadingGate.TopicOf(topic);
        return reading.Sentences.Select(s => (s, ReadingGate.Assess(s, strictness, KnowsVerb, topics))).ToList();
    }

    public async Task<DocumentReport> ReadAsync(DocumentRequest request)
    {
        var source = _catalog.Find(request.SourceId) ?? throw new ArgumentException($"Unknown source '{request.SourceId}'.");
        var strictness = ParseStrictness(request.Strictness);
        var text = DocumentText.Prepare(request.Text);
        if (text.Length == 0) throw new ArgumentException("The document has no prose to read.");
        var title = request.Title.Trim().Length > 0 ? request.Title.Trim() : text.Split('.', 2)[0].Trim();

        // One document at a time: each sentence is checked against memory as the previous ones left it
        await _oneAtATime.WaitAsync();
        try
        {
            var id = $"{SourceCatalog.Slug(title)}-{Interlocked.Increment(ref _counter)}";
            var document = new DocumentRef(id, title, request.Url);
            var report = new DocumentReport
            {
                Id = id, SourceId = source.Id, SourceName = source.Name, Title = title, Url = request.Url, License = source.License,
                Strictness = strictness.ToString().ToLowerInvariant(), ReadAt = _clock.UtcNow
            };

            // The whole document is one discourse: "they" in one sentence can mean the penguins of the one before
            var topic = ReadingGate.TopicOf(title);
            var discourse = _reading.NewDiscourse($"doc:{id}", source.WitnessId);
            discourse.Topic = topic;
            // Read once without memory, to see what is said of each name before deciding whom it means
            if (_identities != null)
            {
                var rehearsal = new DiscourseContext(discourse.DiscourseId, source.WitnessId) { Topic = topic };
                _reading.Compile(text, rehearsal);
                await _identities.BindAsync(discourse, rehearsal, title, source.WitnessId);
            }
            var reading = await _reading.CompileAsync(text, discourse);
            foreach (var sentence in reading.Sentences.Take(Math.Max(1, request.MaxSentences)))
            {
                var row = new DocumentSentence
                {
                    Index = report.Sentences.Count + 1,
                    Text = sentence.Text,
                    Facts = ReadingGate.Claims(sentence).Select(t => t.ToString()).Distinct().ToList()
                };
                report.Sentences.Add(row);

                var verdict = ReadingGate.Assess(sentence, strictness, KnowsVerb, topic);
                if (!verdict.Understood)
                {
                    row.Outcome = verdict.Reason is ReadingGate.Question or ReadingGate.Instruction ? SentenceOutcomes.Skipped : SentenceOutcomes.NotUnderstood;
                    (row.Reason, row.Detail, row.Explanation) = (verdict.Reason, verdict.Detail, verdict.Explanation);
                    continue;
                }

                row.Facts = sentence.Settled.Triples.Count == sentence.Result.Triples.Count ? row.Facts
                    : ReadingGate.Claims(sentence, settled: true).Select(t => t.ToString()).Distinct().ToList();
                row.Unclear = UnclearSentence.Of(sentence.Interpretation);
                var check = await _answerer.CheckAsync(sentence);
                row.Check = check.Text.Length > 0 ? check.Text : null;
                var written = await _reading.WriteAsync(sentence, source.WitnessId, source.Reliability, document);
                row.EdgeIds = written.Asserted.Select(a => a.Edge.Id).Where(e => !e.StartsWith("story:", StringComparison.Ordinal)).Distinct().ToList();
                report.Summary.FactsWritten += row.EdgeIds.Count;
                row.Outcome = check.Verdict switch
                {
                    ClaimVerdicts.Supported => SentenceOutcomes.Known,
                    ClaimVerdicts.Contradicted or ClaimVerdicts.Disputed => SentenceOutcomes.Disputed,
                    _ => SentenceOutcomes.Learned
                };
                if (row.Outcome == SentenceOutcomes.Disputed)
                    _queue.Add(new ReviewItem
                    {
                        Kind = "disputed", Sentence = sentence.Text, SourceId = source.Id, DocumentId = id, DocumentTitle = title,
                        DocumentUrl = request.Url, Note = check.Text, EdgeIds = row.EdgeIds, Facts = row.Facts
                    });
            }

            report.Summary = Summarize(report);
            _documents[id] = report;
            return report;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public IReadOnlyList<DocumentReport> Documents() => _documents.Values.OrderByDescending(d => d.ReadAt).ThenByDescending(d => d.Id).ToList();

    public DocumentReport? Document(string id) => _documents.TryGetValue(id, out var report) ? report : null;

    /// <summary>Everything the reader could not use, grouped by reason (and by verb, for unknown verbs), most common first.</summary>
    public IReadOnlyList<ReadingGap> Gaps(int examples = 5) => _documents.Values
        .SelectMany(d => d.Sentences)
        .Where(s => s.Outcome == SentenceOutcomes.NotUnderstood)
        .GroupBy(s => (s.Reason!, s.Reason == ReadingGate.UnknownVerb ? s.Detail : null))
        .Select(g => new ReadingGap
        {
            Reason = g.Key.Item1,
            Detail = g.Key.Item2,
            Explanation = ReadingGate.Explanations.GetValueOrDefault(g.Key.Item1, g.Key.Item1),
            Count = g.Count(),
            Examples = g.Select(s => s.Text).Distinct().Take(examples).ToList()
        })
        .OrderByDescending(g => g.Count)
        .ThenBy(g => g.Reason, StringComparer.Ordinal)
        .ThenBy(g => g.Detail, StringComparer.Ordinal)
        .ToList();

    public void Reset() => _documents.Clear();

    private static DocumentSummary Summarize(DocumentReport report) => new()
    {
        Sentences = report.Sentences.Count,
        Learned = report.Sentences.Count(s => s.Outcome == SentenceOutcomes.Learned),
        Known = report.Sentences.Count(s => s.Outcome == SentenceOutcomes.Known),
        Disputed = report.Sentences.Count(s => s.Outcome == SentenceOutcomes.Disputed),
        NotUnderstood = report.Sentences.Count(s => s.Outcome == SentenceOutcomes.NotUnderstood),
        Skipped = report.Sentences.Count(s => s.Outcome == SentenceOutcomes.Skipped),
        FactsWritten = report.Summary.FactsWritten
    };
}

/// <summary>
/// Fetches the plain text of an article from a Wikimedia wiki (Simple English Wikipedia, Wikijunior on Wikibooks; both
/// CC BY-SA 4.0) through the MediaWiki API, one request at a time as Wikimedia's robot policy asks.
/// </summary>
public class MediaWikiClient
{
    private static readonly IReadOnlyDictionary<string, string> Hosts = new Dictionary<string, string>
    {
        ["simple-wikipedia"] = "simple.wikipedia.org",
        ["wikijunior"] = "en.wikibooks.org"
    };

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public MediaWikiClient(IConfiguration configuration)
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        // Wikimedia asks automated clients to name themselves with a way to reach them: set PrimeForge:UserAgent, e.g.
        // "PrimeForge/0.1 (https://example.org/you; you@example.org)". Generic agents may be refused.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(configuration["PrimeForge:UserAgent"] ?? "PrimeForge-reader/0.1");
    }

    public static bool CanFetch(string? fetcher) => fetcher != null && Hosts.ContainsKey(fetcher);

    public record Article(string Title, string Url, string Text);

    public async Task<Article> FetchAsync(string fetcher, string title, CancellationToken cancellationToken = default)
    {
        if (!Hosts.TryGetValue(fetcher, out var host)) throw new ArgumentException($"No fetcher '{fetcher}'.");
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Name an article.");
        var url = $"https://{host}/w/api.php?action=query&prop=extracts&explaintext=1&exsectionformat=plain&redirects=1&format=json&formatversion=2&titles={Uri.EscapeDataString(title.Trim())}";
        string json;
        await _oneAtATime.WaitAsync(cancellationToken);
        try
        {
            json = await _http.GetStringAsync(url, cancellationToken);
        }
        catch (HttpRequestException e)
        {
            throw new LibraryFetchException($"Could not reach {host}: {e.Message}");
        }
        finally
        {
            _oneAtATime.Release();
        }
        using var doc = JsonDocument.Parse(json);
        var page = doc.RootElement.GetProperty("query").GetProperty("pages")[0];
        if (page.TryGetProperty("missing", out _) || page.TryGetProperty("invalid", out _) || !page.TryGetProperty("extract", out var extract))
            throw new LibraryFetchException($"{host} has no page called \"{title.Trim()}\".");
        var name = page.GetProperty("title").GetString() ?? title.Trim();
        return new Article(name, $"https://{host}/wiki/{Uri.EscapeDataString(name.Replace(' ', '_')).Replace("%2F", "/").Replace("%3A", ":")}", extract.GetString() ?? string.Empty);
    }
}

public class LibraryFetchException : Exception
{
    public LibraryFetchException(string message) : base(message) { }
}

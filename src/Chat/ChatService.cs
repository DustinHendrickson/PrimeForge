using System.Collections.Concurrent;
using System.Diagnostics;

namespace PrimeForge;

public static class ChatSpeakers
{
    /// <summary>The person: read as the user's turn, then answered by the model when one is connected.</summary>
    public const string User = "user";

    /// <summary>Text typed as if the model wrote it: read as the model's turn (checked against memory), never answered.</summary>
    public const string Llm = "llm";
}

public class ChatRequest
{
    public string ConversationId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>See ChatSpeakers.</summary>
    public string Speaker { get; set; } = ChatSpeakers.User;
}

/// <summary>One exchange: what PrimeForge made of the message, the model's reply, and what PrimeForge made of that.</summary>
public class ChatTurn
{
    public string ConversationId { get; set; } = string.Empty;
    public string Speaker { get; set; } = ChatSpeakers.User;

    /// <summary>The user's message, read: statements checked and remembered, questions answered from memory.</summary>
    public TurnResult? User { get; set; }

    /// <summary>The model's reply (null with no model connected, or when the call failed).</summary>
    public ChatReply? Reply { get; set; }

    /// <summary>The model's reply (or text typed as the LLM), checked: contradictions held back, echoes not counted as evidence.</summary>
    public TurnResult? Model { get; set; }

    /// <summary>Why the model did not reply, for the person using the demo.</summary>
    public string? Error { get; set; }
}

public class ChatReply
{
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public long Milliseconds { get; set; }

    /// <summary>What PrimeForge added to the prompt beside the user's message (empty: memory had nothing relevant).</summary>
    public string Grounding { get; set; } = string.Empty;
}

public class MemoryView
{
    public List<MemoryFact> Facts { get; set; } = new();

    /// <summary>Facts not shown: background knowledge (the lexicon, unsourced associations) when it is hidden, or past the limit.</summary>
    public int Hidden { get; set; }

    /// <summary>A local graph (in memory or a file) can be wiped; a Neo4j graph cannot (from here).</summary>
    public bool CanReset { get; set; }

    /// <summary>Names in use that more than one goes by, with what tells them apart.</summary>
    public List<SharedName> SharedNames { get; set; } = new();
}

public class SharedName
{
    public string Name { get; set; } = string.Empty;
    public List<NamedEntity> Entities { get; set; } = new();
}

public class MemoryFact
{
    /// <summary>Prime Story Storage line: TYPE: {from, to}.</summary>
    public string Line { get; set; } = string.Empty;
    public string EdgeId { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public double Confidence { get; set; }

    /// <summary>Retrieval probability now (ACT-R): how readily the fact comes to mind.</summary>
    public double Strength { get; set; }

    public int ReinforcementCount { get; set; }
    public DateTime LastUsed { get; set; }

    /// <summary>Lexicon knowledge or an association with no source.</summary>
    public bool Background { get; set; }

    /// <summary>Distinct sources behind it: what confidence counts (repeats from one source count once).</summary>
    public int Witnesses { get; set; }

    /// <summary>A reviewer's verdict: confirmed, overruled or misread (null when nobody has reviewed it).</summary>
    public string? Review { get; set; }
    public string? ReviewedBy { get; set; }

    public List<MemorySource> Sources { get; set; } = new();
}

public class MemorySource
{
    public string Id { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public double Reliability { get; set; }

    /// <summary>The document it was read from, for a library reading.</summary>
    public string? Document { get; set; }
    public string? Url { get; set; }

    /// <summary>When it says the fact held: past, until / since the event it tells, future; null = when it was said.</summary>
    public string? When { get; set; }

    /// <summary>The Prime Script that read it.</summary>
    public string? Script { get; set; }
}

public class LlmSettingsView
{
    public string Provider { get; set; } = LlmProviders.None;
    public IReadOnlyList<string> Providers { get; set; } = LlmProviders.All;
    public string ClaudeModel { get; set; } = ClaudeLlmClient.DefaultModel;
    public IReadOnlyList<string> ClaudeModels { get; set; } = ClaudeLlmClient.Models;

    /// <summary>Where Claude's credentials come from: pasted, environment (ANTHROPIC_API_KEY) or none (the SDK will try an `ant auth login` profile). The key itself is never returned.</summary>
    public string ClaudeKey { get; set; } = "none";

    public string OllamaUrl { get; set; } = OllamaLlmClient.DefaultUrl;
    public string OllamaModel { get; set; } = OllamaLlmClient.DefaultModel;
}

/// <summary>Fields left null keep their value. ClaudeApiKey: null keeps the pasted key, an empty string forgets it.</summary>
public class LlmSettingsUpdate
{
    public string? Provider { get; set; }
    public string? ClaudeModel { get; set; }
    public string? ClaudeApiKey { get; set; }
    public string? OllamaUrl { get; set; }
    public string? OllamaModel { get; set; }
}

/// <summary>
/// The demo chat: the sidecar loop end to end. The user's message is read first (remembered, checked, questions
/// answered); when a model is connected, its prompt carries PrimeForge's grounding, and its reply is read back as the
/// model's turn, so a contradiction is held back instead of remembered. With no model, PrimeForge answers alone, and
/// text typed "as the LLM" shows the checking without one.
/// </summary>
public class ChatService
{
    public const string SystemPrompt = """
        You are the language model in a PrimeForge demo chat. PrimeForge is a memory that runs beside you: it reads every message, stores each fact with who said it and how far to trust it, and checks your replies against what it knows.

        A user message may end with a <primeforge_memory> block: answers and facts PrimeForge already holds, each with a confidence from 0 to 1. Treat it as your memory of what this user has told you. Prefer it to your own assumptions, and if the user says something that conflicts with it, say so politely. Do not mention the block or its tags.

        PrimeForge reads your reply one sentence at a time with a rule-based parser. Write short, plain declarative sentences with one fact each. Use no lists, markdown or emoji. Keep each reply to one to four sentences.
        """;

    private readonly ISidecarService _sidecar;
    private readonly ISemanticEdgeRepository _repository;
    private readonly ReinforcementConfig _config;
    private readonly Dictionary<string, ILlmClient> _clients;
    private readonly ConcurrentDictionary<string, List<LlmMessage>> _histories = new(StringComparer.Ordinal);
    private readonly object _lock = new();
    private LlmSettings _settings = new();

    private readonly IdentityService? _identities;

    public ChatService(ISidecarService sidecar, ISemanticEdgeRepository repository, ReinforcementConfig config, IEnumerable<ILlmClient> clients, IdentityService? identities = null)
    {
        _identities = identities;
        _sidecar = sidecar;
        _repository = repository;
        _config = config;
        _clients = clients.ToDictionary(c => c.Provider, StringComparer.Ordinal);
    }

    public async Task<ChatTurn> SendAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.ConversationId)) throw new ArgumentException("A chat needs a conversation id.", nameof(request));
        var text = request.Text.Trim();
        var speaker = request.Speaker == ChatSpeakers.Llm ? ChatSpeakers.Llm : ChatSpeakers.User;
        var turn = new ChatTurn { ConversationId = request.ConversationId, Speaker = speaker };
        var history = _histories.GetOrAdd(request.ConversationId, _ => new List<LlmMessage>());

        if (speaker == ChatSpeakers.Llm)
        {
            turn.Model = await _sidecar.ReadModelTurnAsync(new TurnRequest { Text = text, ConversationId = request.ConversationId });
            lock (history) history.Add(new LlmMessage { Role = "assistant", Text = text });
            return turn;
        }

        turn.User = await _sidecar.ReadUserTurnAsync(new TurnRequest { Text = text, ConversationId = request.ConversationId });
        var settings = CurrentSettings();
        var grounding = turn.User.Grounding.Trim();
        var content = grounding.Length == 0 ? text : $"{text}\n\n<primeforge_memory>\n{grounding}\n</primeforge_memory>";
        List<LlmMessage> messages;
        lock (history)
        {
            history.Add(new LlmMessage { Role = "user", Text = content });
            messages = Alternating(history);
        }
        if (!_clients.TryGetValue(settings.Provider, out var client)) return turn;

        var watch = Stopwatch.StartNew();
        string reply;
        try
        {
            reply = await client.ReplyAsync(settings, SystemPrompt, messages, cancellationToken);
        }
        catch (LlmException e)
        {
            turn.Error = e.Message;
            return turn;
        }
        turn.Reply = new ChatReply
        {
            Provider = client.Provider,
            Model = client.Provider == LlmProviders.Claude ? settings.ClaudeModel : settings.OllamaModel,
            Text = reply,
            Milliseconds = watch.ElapsedMilliseconds,
            Grounding = grounding
        };
        lock (history) history.Add(new LlmMessage { Role = "assistant", Text = reply });
        turn.Model = await _sidecar.ReadModelTurnAsync(new TurnRequest { Text = reply, ConversationId = request.ConversationId });
        return turn;
    }

    /// <summary>Everything in memory, most recently used first, as lines a person can read.</summary>
    /// <param name="query">Words every shown fact must contain (in its endpoints or relation), searched across all of memory.</param>
    public async Task<MemoryView> MemoryAsync(bool includeBackground, int limit, string? query = null)
    {
        limit = Math.Clamp(limit, 1, 2000);
        var terms = (query ?? string.Empty).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var view = new MemoryView { CanReset = _repository is ILocalGraph };
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var shared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in await _repository.GetRecentFactsAsync(10000))
        {
            var edge = fact.Edge;
            // Story internals (ACTOR, EVENT ...) surface through the relation that points at the story
            if (edge.FromNodeId.StartsWith("story:", StringComparison.Ordinal)) continue;
            var (from, to) = (await NameAsync(edge.FromNodeId, names), await NameAsync(edge.ToNodeId, names));
            if (edge.Type == "IS" && from == to) continue;
            if (terms.Length > 0 && !terms.All($"{from} {edge.Type} {to}".ToLowerInvariant().Contains)) continue;

            var background = edge.Sources.Count == 0 || edge.Sources.All(s => s.SourceId == "lexicon");
            if ((background && !includeBackground) || view.Facts.Count >= limit)
            {
                view.Hidden++;
                continue;
            }
            foreach (var node in new[] { await _repository.GetNodeAsync(edge.FromNodeId), await _repository.GetNodeAsync(edge.ToNodeId) })
                if (node is { Scope: EdgeScope.Instance } && Identities.IsName(node.Name)) shared.Add(node.Name);
            view.Facts.Add(ToMemoryFact(edge, from, to, fact.RetrievalProbability, _config.DefaultSourceReliability));
        }
        if (_identities != null)
            foreach (var name in shared.OrderBy(n => n, StringComparer.Ordinal).Take(MostSharedNames))
                if (await _identities.ListAsync(name) is { } entities && (entities.Count > 1 || entities.Any(e => e.JoinedFrom.Count > 0)))
                    view.SharedNames.Add(new SharedName { Name = name, Entities = entities.Take(MostSharedNames).ToList() });
        return view;
    }

    private const int MostSharedNames = 20;

    /// <summary>One fact as the memory panel shows it.</summary>
    public static MemoryFact ToMemoryFact(SemanticEdge edge, string from, string to, double strength, double defaultReliability = 0.6) => new()
    {
        Line = $"{edge.Type}: {{{from}, {to}}}",
        EdgeId = edge.Id,
        Type = edge.Type,
        From = from,
        To = to,
        Scope = edge.Scope.ToString(),
        Confidence = edge.Confidence,
        Strength = strength,
        ReinforcementCount = edge.ReinforcementCount,
        LastUsed = edge.LastAccessedAt,
        Background = edge.Sources.Count == 0 || edge.Sources.All(s => s.SourceId == SemanticGraphService.LexiconSourceId),
        Witnesses = edge.Sources.Select(s => s.SourceId).Distinct(StringComparer.Ordinal).Count(),
        Review = edge.Metadata.GetValueOrDefault(ReviewService.ReviewKey),
        ReviewedBy = edge.Metadata.GetValueOrDefault("reviewedBy"),
        Sources = edge.Sources.Select(s => new MemorySource
        {
            Id = s.SourceId,
            Text = s.RawText,
            Reliability = s.Reliability ?? defaultReliability,
            Document = s.Provenance?.DocumentTitle,
            Url = s.Provenance?.DocumentUrl,
            When = s.Provenance?.When is { Relation: not FactTime.Undated } when ? when.ToString() : null,
            Script = s.Provenance?.ScriptId is { Length: > 0 } script ? script : null
        }).ToList()
    };

    /// <summary>Forgets every fact and conversation. Only a graph this process owns (in memory or a local file) can be reset.</summary>
    public bool Reset()
    {
        if (_repository is not ILocalGraph local) return false;
        local.Clear();
        _histories.Clear();
        return true;
    }

    public LlmSettingsView Settings()
    {
        var settings = CurrentSettings();
        return new LlmSettingsView
        {
            Provider = settings.Provider,
            ClaudeModel = settings.ClaudeModel,
            ClaudeKey = !string.IsNullOrWhiteSpace(settings.ClaudeApiKey) ? "pasted"
                : !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")) ? "environment"
                : "none",
            OllamaUrl = settings.OllamaUrl,
            OllamaModel = settings.OllamaModel
        };
    }

    /// <exception cref="ArgumentException">An unknown provider or Claude model.</exception>
    public LlmSettingsView UpdateSettings(LlmSettingsUpdate update)
    {
        if (update.Provider != null && !LlmProviders.All.Contains(update.Provider))
            throw new ArgumentException($"Unknown provider {update.Provider}: use one of {string.Join(", ", LlmProviders.All)}.");
        if (update.ClaudeModel != null && !ClaudeLlmClient.Models.Contains(update.ClaudeModel))
            throw new ArgumentException($"Unknown Claude model {update.ClaudeModel}: use one of {string.Join(", ", ClaudeLlmClient.Models)}.");
        lock (_lock)
        {
            var next = _settings.Copy();
            if (update.Provider != null) next.Provider = update.Provider;
            if (update.ClaudeModel != null) next.ClaudeModel = update.ClaudeModel;
            if (update.ClaudeApiKey != null) next.ClaudeApiKey = update.ClaudeApiKey.Trim().Length == 0 ? null : update.ClaudeApiKey.Trim();
            if (!string.IsNullOrWhiteSpace(update.OllamaUrl)) next.OllamaUrl = update.OllamaUrl.Trim();
            if (!string.IsNullOrWhiteSpace(update.OllamaModel)) next.OllamaModel = update.OllamaModel.Trim();
            _settings = next;
        }
        return Settings();
    }

    public Task<IReadOnlyList<string>> OllamaModelsAsync(string? url, CancellationToken cancellationToken) =>
        _clients.TryGetValue(LlmProviders.Ollama, out var client) && client is OllamaLlmClient ollama
            ? ollama.ListModelsAsync(url, cancellationToken)
            : Task.FromResult<IReadOnlyList<string>>([]);

    private LlmSettings CurrentSettings()
    {
        lock (_lock) return _settings.Copy();
    }

    /// <summary>
    /// The history as the model APIs want it: starting with the user, roles alternating. Text typed as the LLM before
    /// any user message is dropped; consecutive messages from one side (a failed call, typed LLM text) are joined.
    /// </summary>
    private static List<LlmMessage> Alternating(IEnumerable<LlmMessage> history)
    {
        var messages = new List<LlmMessage>();
        foreach (var message in history.SkipWhile(m => m.Role != "user"))
        {
            if (messages.Count > 0 && messages[^1].Role == message.Role)
                messages[^1] = new LlmMessage { Role = message.Role, Text = messages[^1].Text + "\n\n" + message.Text };
            else
                messages.Add(new LlmMessage { Role = message.Role, Text = message.Text });
        }
        return messages;
    }

    /// <summary>A referent's name ("hair", not hair#demo.1; a story by its event, "fly").</summary>
    private async Task<string> NameAsync(string nodeId, Dictionary<string, string> names)
    {
        if (names.TryGetValue(nodeId, out var known)) return known;
        var node = await _repository.GetNodeAsync(nodeId);
        var name = node?.Name is { Length: > 0 } stored ? stored : nodeId;
        if (node is { Scope: EdgeScope.Instance }) name = await Identities.LabelAsync(_repository, nodeId, name);
        name = name.StartsWith("story:", StringComparison.Ordinal) && name.Length > 6 ? name[6..] : name;
        names[nodeId] = name;
        return name;
    }
}

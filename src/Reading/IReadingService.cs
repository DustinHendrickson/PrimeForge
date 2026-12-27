namespace PrimeForge;

/// <summary>
/// The full reading pipeline: text → sentences → syntax trees → RG Trees → Prime Scripts → reinforced graph edges.
/// Built to sit beside an LLM and read every message in both directions.
/// </summary>
public interface IReadingService
{
    /// <summary>Compiles text to meaning by itself: names mean whoever this text calls that (for trying scripts, and tests).</summary>
    ReadResult Compile(string text, DiscourseContext discourse);

    /// <summary>Compiles text against memory, without writing to it: a name means one of those known by it, or someone new.</summary>
    Task<ReadResult> CompileAsync(string text, DiscourseContext discourse);

    /// <summary>Compiles text and writes it to the graph as assertions from the request's source.</summary>
    Task<ReadResult> ReadAsync(ReadRequest request);

    /// <summary>
    /// The live discourse of a conversation (created on first use), with "I" and "you" set for the next text. Compiling
    /// in it moves the conversation on; for a look that changes nothing, compile in its Snapshot().
    /// </summary>
    DiscourseContext Conversation(string? conversationId, string speakerId, string? addresseeId = null);

    /// <summary>A discourse of its own that is written to the graph (a document), its ids marked with this run's mark.</summary>
    DiscourseContext NewDiscourse(string discourseId, string speakerId);

    /// <summary>Writes one compiled sentence to the graph as assertions from the source (what ReadAsync does per sentence).</summary>
    Task<SemanticResultReinforcement> WriteAsync(SentenceReading sentence, string sourceId, double reliability, DocumentRef? document = null);
}

public class ReadRequest
{
    public string Text { get; set; } = string.Empty;

    /// <summary>Independent source identity (document id, user id, model id). Repeats from one source never raise confidence.</summary>
    public string SourceId { get; set; } = "api";

    /// <summary>user, llm, document or system — sets the default reliability (see ReinforcementConfig).</summary>
    public string Role { get; set; } = "user";

    /// <summary>0..1; overrides the role's default reliability.</summary>
    public double? Reliability { get; set; }

    /// <summary>Messages with the same conversation id share referents and pronoun antecedents.</summary>
    public string? ConversationId { get; set; }

    /// <summary>Node id for "I" in this text (defaults to SourceId).</summary>
    public string? SpeakerId { get; set; }

    /// <summary>Node id for "you" in this text.</summary>
    public string? AddresseeId { get; set; }
}

public class ReadResult
{
    public string DiscourseId { get; set; } = string.Empty;
    public List<SentenceReading> Sentences { get; set; } = new();

    /// <summary>Set by ReadAsync: what was written to the graph.</summary>
    public List<string> AssertedEdgeIds { get; set; } = new();
    public List<string> CoOccurredEdgeIds { get; set; } = new();

    public IEnumerable<string> StoryStorage => Sentences.SelectMany(s => s.StoryStorage);
}

public class SentenceReading
{
    public string SentenceId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>Bracketed rendering of the dependency tree.</summary>
    public string SyntaxTree { get; set; } = string.Empty;

    public RgTreeDto RgTree { get; set; } = new();

    /// <summary>The whole of the reading taken first. While Interpretation is open, only Settled may be stored.</summary>
    public SemanticResult Result { get; set; } = new();

    /// <summary>What every reading of the sentence says: the same as Result when there is only one.</summary>
    public SemanticResult Settled { get; set; } = new();

    /// <summary>Where the sentence could be read more than one way, and what settled it, if anything did.</summary>
    public List<Choice> Choices { get; set; } = new();

    /// <summary>Set when the readings say different things and nothing decides between them.</summary>
    public Interpretation? Interpretation { get; set; }

    /// <summary>Words the grammar found no place for: the sentence was only partly read.</summary>
    public List<string> Unread { get; set; } = new();

    /// <summary>The settled facts, one line each.</summary>
    public List<string> StoryStorage { get; set; } = new();
}

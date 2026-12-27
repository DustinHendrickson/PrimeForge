namespace PrimeForge;

/// <summary>
/// PrimeForge beside an LLM, one conversation turn at a time, reading both directions in order:
/// <list type="bullet">
/// <item>The user's message, before the model sees it: each statement is checked against memory and then remembered;
/// each question is answered from memory (including what the message said before it); the facts the message calls to
/// mind come back as grounding for the prompt.</item>
/// <item>The model's reply, after: each statement is checked against memory before anything is written. A contradiction
/// is held back rather than remembered (a likely hallucination); a repeat of something known is an echo, not evidence,
/// so it only strengthens the facts it used; anything new is remembered at the model's low reliability.</item>
/// </list>
/// </summary>
public interface ISidecarService
{
    Task<TurnResult> ReadUserTurnAsync(TurnRequest request);

    Task<TurnResult> ReadModelTurnAsync(TurnRequest request);
}

public class TurnRequest
{
    public string Text { get; set; } = string.Empty;

    /// <summary>Both sides of one conversation share it, so "it", "the dog" and "my dog" carry across turns.</summary>
    public string ConversationId { get; set; } = string.Empty;

    /// <summary>Who wrote the text: the user's id ("I" in their message) or the model's. Defaults: user / assistant.</summary>
    public string? SourceId { get; set; }

    /// <summary>The other side ("you" in the text). Defaults: assistant for the user's turn, user for the model's.</summary>
    public string? AddresseeId { get; set; }

    /// <summary>0..1; overrides the role's reliability (ReinforcementConfig: user, or llm for the model).</summary>
    public double? Reliability { get; set; }

    /// <summary>Model turn only: remember contradicted statements anyway (at the model's reliability) instead of holding them back.</summary>
    public bool WriteContradicted { get; set; }

    /// <summary>Grounding size and reach (user turn): most facts returned, activation depth and cut-off.</summary>
    public int MaxFacts { get; set; } = 25;
    public int Depth { get; set; } = 2;
    public double Threshold { get; set; } = 0.01;
}

public static class TurnActions
{
    /// <summary>Written to the graph as an assertion from the turn's source.</summary>
    public const string Remembered = "remembered";

    /// <summary>Contradicts memory: not written.</summary>
    public const string HeldBack = "held-back";

    /// <summary>Already known: not asserted again (an echo is not evidence); the facts it used were strengthened.</summary>
    public const string Echoed = "echoed";

    /// <summary>A question: answered from memory, nothing written.</summary>
    public const string Answered = "answered";

    /// <summary>A request or exclamation: nothing to remember.</summary>
    public const string Skipped = "skipped";
}

public class TurnResult
{
    public string ConversationId { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;

    /// <summary>user or llm.</summary>
    public string Role { get; set; } = "user";

    /// <summary>Every sentence, in order, with what memory said about it and what was done with it.</summary>
    public List<TurnSentence> Sentences { get; set; } = new();

    /// <summary>User turn: the facts most called to mind by the message (null for the model's turn).</summary>
    public GroundingContext? Context { get; set; }

    public TurnSummary Summary { get; set; } = new();

    /// <summary>
    /// Plain text for the model. User turn: answers from memory, conflicts with memory, relevant facts — to put in the
    /// prompt. Model turn: what in the reply memory contradicts — to show, or to send back for a correction. Empty when
    /// there is nothing to say.
    /// </summary>
    public string Grounding { get; set; } = string.Empty;
}

public class TurnSentence
{
    public string SentenceId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>declarative, interrogative or imperative.</summary>
    public string Mood { get; set; } = string.Empty;

    /// <summary>See TurnActions.</summary>
    public string Action { get; set; } = TurnActions.Skipped;

    /// <summary>A statement, checked against memory before it was written.</summary>
    public SentenceCheck? Check { get; set; }

    /// <summary>A question, answered from memory.</summary>
    public Answer? Answer { get; set; }

    /// <summary>Set when a statement can be read more than one way: what to ask, and the id to answer with. What depends on it is not in memory yet.</summary>
    public UnclearSentence? Unclear { get; set; }

    /// <summary>Names taken to mean the only one known by them, though this conversation had not said so.</summary>
    public List<AssumedIdentity> Assumed { get; set; } = new();

    /// <summary>Words the grammar found no place for.</summary>
    public List<string> Unread { get; set; } = new();

    public List<string> StoryStorage { get; set; } = new();
}

/// <summary>"Dustin" was taken to be the Dustin already known. Wrong? POST /api/identity/split with these two ids.</summary>
public class AssumedIdentity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Who it was taken to be, in words: "Dustin (doctor, Ohio)".</summary>
    public string As { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string SentenceId { get; set; } = string.Empty;
}

public class UnclearSentence
{
    public string InterpretationId { get; set; } = string.Empty;
    public List<Choice> Choices { get; set; } = new();

    /// <summary>Too many readings to choose from: it has to be said more simply.</summary>
    public bool TooMany { get; set; }

    public static UnclearSentence? Of(Interpretation? open) => open == null ? null
        : new UnclearSentence { InterpretationId = open.Id, Choices = open.Choices, TooMany = open.TooMany };
}

public class TurnSummary
{
    public int Statements { get; set; }
    public int Supported { get; set; }
    public int Contradicted { get; set; }
    public int New { get; set; }

    /// <summary>Possible, partly or disputed: memory has a weaker or mixed version.</summary>
    public int Qualified { get; set; }

    public int Questions { get; set; }

    /// <summary>Questions memory could answer (anything but unknown).</summary>
    public int Answered { get; set; }

    public int Remembered { get; set; }
    public int HeldBack { get; set; }
}

namespace PrimeForge;

/// <summary>
/// Reading comprehension, checked: reads a question exactly as the reading pipeline reads any sentence (nothing is
/// written), turns its QUESTION(...) facts into goals over the graph, and answers from what has been read, with the
/// edges, sources and inference steps that decided it.
/// </summary>
public interface IQuestionAnswerer
{
    /// <summary>Answers every question sentence in the text, in order.</summary>
    Task<AskResult> AskAsync(AskRequest request);
}

public class AskRequest
{
    public string Question { get; set; } = string.Empty;

    /// <summary>Read the question inside this conversation, so "it", "the dog" and "my dog" mean what they meant there.
    /// The conversation itself is not changed.</summary>
    public string? ConversationId { get; set; }

    /// <summary>Node id for "I" in the question.</summary>
    public string? SpeakerId { get; set; }

    /// <summary>Node id for "you" in the question.</summary>
    public string? AddresseeId { get; set; }

    /// <summary>Record a SuccessfulUse on the edges that decided each answer (raises Strength; Confidence never moves).</summary>
    public bool Reinforce { get; set; }

    /// <summary>Source id recorded with SuccessfulUse reinforcement.</summary>
    public string SourceId { get; set; } = "query";
}

public class AskResult
{
    public List<Answer> Answers { get; set; } = new();
}

public static class Verdicts
{
    public const string Yes = "yes";
    public const string No = "no";
    public const string Maybe = "maybe";

    /// <summary>True of some (some dogs have spots), not in general.</summary>
    public const string Partly = "partly";

    /// <summary>Equally specific evidence both ways (two sources disagree).</summary>
    public const string Conflicting = "conflicting";

    public const string Unknown = "unknown";

    /// <summary>A wh-question with at least one answer.</summary>
    public const string Answered = "answered";
}

public class Answer
{
    public string Question { get; set; } = string.Empty;
    public string SentenceId { get; set; } = string.Empty;

    /// <summary>who / what / which / where / when / why / how / how many..., or null for a yes/no question.</summary>
    public string? WhWord { get; set; }

    /// <summary>yes / no / maybe / partly / conflicting / unknown for yes/no questions; answered / unknown for wh-questions.</summary>
    public string Verdict { get; set; } = Verdicts.Unknown;

    /// <summary>One-line rendering of the answer and what decided it.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>0..1: how far the deciding edges can be trusted together (product of their confidences).</summary>
    public double Confidence { get; set; }

    /// <summary>What the question asks of the graph, as Prime Story Storage patterns (?x marks an unknown).</summary>
    public List<string> Goals { get; set; } = new();

    /// <summary>For "how many": the total, when every item's number is known (0 when the graph denies any).</summary>
    public int? Count { get; set; }

    /// <summary>Answers to a wh-question, best first.</summary>
    public List<AnswerItem> Items { get; set; } = new();

    /// <summary>The edges that decided the verdict, with the inference rule each was used by.</summary>
    public List<AnswerEvidence> Evidence { get; set; } = new();

    /// <summary>Reported, hypothetical or asked versions of the fact (THINK(IS), IF(HAS)...): relevant, but they decide nothing.</summary>
    public List<AnswerEvidence> Context { get; set; } = new();
}

public class AnswerItem
{
    public string NodeId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>How the item answers: the relation that matched (INSIDE for a where-question, TIME, BECAUSE...).</summary>
    public string? Relation { get; set; }

    /// <summary>positive / possible / partial / conflicting.</summary>
    public string Polarity { get; set; } = "positive";

    public double Confidence { get; set; }

    /// <summary>True when the answer was inferred (inherited from a kind, or a containing place) rather than read directly.</summary>
    public bool Inferred { get; set; }

    /// <summary>For "how many": how many this item is (two, four, many), from its QUANTITY edge; one for an individual without one.</summary>
    public string? Quantity { get; set; }

    public List<AnswerEvidence> Evidence { get; set; } = new();
}

public class AnswerEvidence
{
    /// <summary>Prime Story Storage line: TYPE: {from, to}.</summary>
    public string Line { get; set; } = string.Empty;
    public string EdgeId { get; set; } = string.Empty;
    public string FromNodeId { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string ToNodeId { get; set; } = string.Empty;

    /// <summary>direct, story, subsumption (IS/KIND chain), inherited (from a kind), instance-of, contained, same-meaning, opposite, type...</summary>
    public string Rule { get; set; } = string.Empty;

    /// <summary>What the edge says about the question: positive / negative / possible / partial / reported.</summary>
    public string Polarity { get; set; } = "positive";

    public double Confidence { get; set; }
    public List<string> Sources { get; set; } = new();

    /// <summary>For a story's EVENT edge: the story in words ("penguin cannot fly").</summary>
    public string? Note { get; set; }
}

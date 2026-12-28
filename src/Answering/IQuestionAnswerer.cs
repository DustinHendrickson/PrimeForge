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

    /// <summary>
    /// Checks every statement in the text against the graph as it stands (nothing is written): each fact the sentence
    /// asserts is a goal, proved, refuted or not found exactly as a yes/no question about it would be.
    /// </summary>
    Task<CheckResult> CheckAsync(CheckRequest request);

    /// <summary>Answers one question already compiled (in whatever discourse the caller keeps).</summary>
    Task<Answer> AnswerAsync(SentenceReading question);

    /// <summary>Checks one statement already compiled against the graph as it stands now.</summary>
    Task<SentenceCheck> CheckAsync(SentenceReading statement);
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

    /// <summary>Answer from what had been read by this moment: "what would you have said on 3 March?" Null = everything read.</summary>
    public DateTime? KnownAsOf { get; set; }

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

    /// <summary>A sentence, or the question itself, can be read more than one way, and the answer changes with it (see Readings).</summary>
    public const string Depends = "depends";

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

    /// <summary>When the verdict is "depends": the answer for each way of reading what was said.</summary>
    public List<AnswerReading> Readings { get; set; } = new();
}

public class AnswerReading
{
    /// <summary>What has to be meant: “she” is Maria.</summary>
    public string If { get; set; } = string.Empty;
    public string Verdict { get; set; } = Verdicts.Unknown;
    public string Text { get; set; } = string.Empty;

    /// <summary>The unclear sentence in memory; empty when it is the question that is unclear.</summary>
    public string InterpretationId { get; set; } = string.Empty;
    public string Sentence { get; set; } = string.Empty;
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

    /// <summary>What the edge says about the question: positive / negative / possible / partial / reported / other-time.</summary>
    public string Polarity { get; set; } = "positive";

    public double Confidence { get; set; }
    public List<string> Sources { get; set; } = new();

    /// <summary>For a state that changed or is not so now: since / until which sentence, in the past, expected. Null when it simply is so.</summary>
    public string? When { get; set; }

    /// <summary>Why it is believed: every sentence behind the edge, who said it, when, and the script that read it.</summary>
    public List<AnswerAssertion> Assertions { get; set; } = new();

    /// <summary>For a story's EVENT edge: the story in words ("penguin cannot fly").</summary>
    public string? Note { get; set; }
}

public class AnswerAssertion
{
    public string Source { get; set; } = string.Empty;
    public string Sentence { get; set; } = string.Empty;

    /// <summary>When it was said or read (transaction time).</summary>
    public DateTime RecordedAt { get; set; }

    /// <summary>When the sentence says it held (valid time): past, since yesterday (2026-01-01)...; null = when it was said.</summary>
    public string? When { get; set; }

    public string SentenceId { get; set; } = string.Empty;
    public string Script { get; set; } = string.Empty;

    /// <summary>Who said which reading was meant, when the sentence could be read more than one way.</summary>
    public string? ChosenBy { get; set; }
    public string? Document { get; set; }
}

public class CheckRequest
{
    public string Text { get; set; } = string.Empty;

    /// <summary>Read the text inside this conversation (pronouns, "the dog"); the conversation itself is not changed.</summary>
    public string? ConversationId { get; set; }

    /// <summary>Node id for "I" in the text.</summary>
    public string? SpeakerId { get; set; }

    /// <summary>Node id for "you" in the text.</summary>
    public string? AddresseeId { get; set; }
}

public class CheckResult
{
    /// <summary>One check per statement (questions and commands assert nothing and are not listed).</summary>
    public List<SentenceCheck> Sentences { get; set; } = new();
}

public static class ClaimVerdicts
{
    /// <summary>The graph already holds it (directly or by inference).</summary>
    public const string Supported = "supported";

    /// <summary>The graph holds the opposite: for an LLM's claim, a likely hallucination.</summary>
    public const string Contradicted = "contradicted";

    /// <summary>The graph only says it might be (MAYBE), or only that it can be (CAN): the claim says more.</summary>
    public const string Possible = "possible";

    /// <summary>The graph says it of some (SOME / MANY / FEW), the claim says it outright.</summary>
    public const string Partly = "partly";

    /// <summary>Equally specific evidence both ways.</summary>
    public const string Disputed = "disputed";

    /// <summary>Nothing read bears on it.</summary>
    public const string New = "new";

    /// <summary>The sentence asserts no fact that can be checked.</summary>
    public const string Empty = "empty";
}

public class SentenceCheck
{
    public string Sentence { get; set; } = string.Empty;
    public string SentenceId { get; set; } = string.Empty;

    /// <summary>The sentence as a whole: contradicted if any fact is, then new, disputed, possible, partly; supported when all are.</summary>
    public string Verdict { get; set; } = ClaimVerdicts.Empty;

    /// <summary>One-line rendering of the verdict and what decided it.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>How far the deciding edges hold together (for a contradiction: the strongest denial).</summary>
    public double Confidence { get; set; }

    /// <summary>Each fact the sentence asserts, checked.</summary>
    public List<ClaimCheck> Claims { get; set; } = new();

    public List<AnswerEvidence> Evidence { get; set; } = new();

    /// <summary>Reported or hypothetical versions of the facts: relevant, but they decide nothing.</summary>
    public List<AnswerEvidence> Context { get; set; } = new();
}

public class ClaimCheck
{
    /// <summary>The fact as a Prime Story Storage pattern (?x marks someone or something the sentence introduces).</summary>
    public string Claim { get; set; } = string.Empty;

    public string Verdict { get; set; } = ClaimVerdicts.New;
    public double Confidence { get; set; }
    public List<AnswerEvidence> Evidence { get; set; } = new();
}

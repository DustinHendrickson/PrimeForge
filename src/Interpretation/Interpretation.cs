using System.Text.Json.Serialization;

namespace PrimeForge;

public static class ChoiceKinds
{
    /// <summary>Who or what a pronoun means.</summary>
    public const string Pronoun = "pronoun";

    /// <summary>What a prepositional phrase goes with: the event, or a thing named before it.</summary>
    public const string Attachment = "attachment";

    /// <summary>Which of those who share a name is meant.</summary>
    public const string Name = "name";
}

public static class ChoiceStatuses
{
    /// <summary>Nothing in the words decides it.</summary>
    public const string Open = "open";

    /// <summary>A stated rule decided it (Rule says which).</summary>
    public const string Rule = "rule";

    /// <summary>A person decided it (By says who).</summary>
    public const string Person = "person";
}

public class ChoiceOption
{
    public string Id { get; set; } = string.Empty;

    /// <summary>The option in words: "Maria", "the man with the telescope".</summary>
    public string Text { get; set; } = string.Empty;
}

/// <summary>One point at which a sentence can be read more than one way, with every way listed and who settled it.</summary>
public class Choice
{
    /// <summary>Unique within the sentence.</summary>
    public string Id { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;

    /// <summary>The words that can be read more than one way: "she", "with the telescope".</summary>
    public string Words { get; set; } = string.Empty;
    public List<ChoiceOption> Options { get; set; } = new();

    /// <summary>The option taken; for an open choice, only the one the reader would guess first.</summary>
    public string Chosen { get; set; } = string.Empty;
    public string Status { get; set; } = ChoiceStatuses.Open;

    /// <summary>Why Chosen comes first.</summary>
    public string Rule { get; set; } = string.Empty;
    public string? By { get; set; }
    public DateTime? At { get; set; }

    /// <summary>Taken for granted, not known: the only one of that name.</summary>
    public bool Assumed { get; set; }

    /// <summary>An earlier choice this one goes with ("{interpretation}|{choice}"): the same "he", the same "Dustin". Settling that settles this.</summary>
    public string? Follows { get; set; }

    /// <summary>Settled by the choice it follows, not by itself.</summary>
    public bool Followed { get; set; }

    public Choice Copy() => new()
    {
        Id = Id, Kind = Kind, Words = Words, Chosen = Chosen, Status = Status, Rule = Rule, Assumed = Assumed, Follows = Follows,
        Options = Options.Select(o => new ChoiceOption { Id = o.Id, Text = o.Text }).ToList()
    };

    public string TextOf(string optionId) => Options.FirstOrDefault(o => o.Id == optionId)?.Text ?? optionId;
}

/// <summary>One way to read the whole sentence, and the facts that hold only if it is meant that way.</summary>
public class SentenceVariant
{
    /// <summary>Choice id → option id.</summary>
    public Dictionary<string, string> Selection { get; set; } = new();

    /// <summary>What this reading says beyond what every reading says.</summary>
    public List<TripleFact> Facts { get; set; } = new();

    /// <summary>The whole reading, while the sentence is being handled (not kept).</summary>
    [JsonIgnore] public SemanticResult Result { get; set; } = new();
}

/// <summary>
/// A sentence whose reading is not settled. It lives beside the graph, never in it: the graph holds what was asserted,
/// and a reading nobody has chosen is not an assertion. What all readings agree on is stored as usual.
/// </summary>
public class Interpretation
{
    /// <summary>The sentence id.</summary>
    public string Id { get; set; } = string.Empty;
    public string Sentence { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public double Reliability { get; set; }
    public DocumentRef? Document { get; set; }

    /// <summary>When it was said; facts written after a later choice still count from here.</summary>
    public DateTime RecordedAt { get; set; }

    public List<Choice> Choices { get; set; } = new();
    public List<SentenceVariant> Variants { get; set; } = new();

    /// <summary>More readings than are worth listing: nothing is stored, and only the first are kept here.</summary>
    public bool TooMany { get; set; }

    /// <summary>Edges written because of a choice, to be withdrawn if it changes.</summary>
    public List<string> Written { get; set; } = new();

    /// <summary>The readings the choices made so far still allow.</summary>
    [JsonIgnore]
    public IReadOnlyList<SentenceVariant> Possible
    {
        get
        {
            var made = Choices.Where(c => c.Status != ChoiceStatuses.Open).ToList();
            return Variants.Where(v => made.All(c => v.Selection.GetValueOrDefault(c.Id) == c.Chosen)).ToList();
        }
    }

    [JsonIgnore] public bool IsOpen => Possible.Count > 1;

    /// <summary>"“she” is Maria": what has to be meant for a variant, naming only choices that are still open.</summary>
    public string Describe(SentenceVariant variant) => string.Join(" and ", Choices
        .Where(c => c.Status == ChoiceStatuses.Open && variant.Selection.ContainsKey(c.Id))
        .Select(c => c.Kind is ChoiceKinds.Pronoun or ChoiceKinds.Name
            ? $"“{c.Words}” is {c.TextOf(variant.Selection[c.Id])}"
            : $"it means “{c.TextOf(variant.Selection[c.Id])}”"));

    /// <summary>The facts true on every one of these readings, taken from the first.</summary>
    public static List<TripleFact> Common(IReadOnlyList<List<TripleFact>> readings)
    {
        if (readings.Count == 0) return new List<TripleFact>();
        var keys = readings.Skip(1).Select(r => r.Select(Key).ToHashSet()).ToList();
        return readings[0].Where(t => keys.All(k => k.Contains(Key(t)))).ToList();
    }

    public static string Key(TripleFact t) =>
        $"{t.ResolvedSubjectId}|{t.Type}|{t.ResolvedObjectId}|{t.Provenance.When?.Relation}|{t.Metadata.GetValueOrDefault("polarity")}";
}

/// <summary>
/// One pass over one sentence: which options to take, and the choices met on the way. Referent ids are shared by every
/// pass over the sentence, so "the man" is the same man on each reading.
/// </summary>
public class ReadingPass
{
    public ReadingPass(IReadOnlyDictionary<string, string>? selection = null, Dictionary<string, string>? referentIds = null)
    {
        Selection = selection ?? new Dictionary<string, string>();
        ReferentIds = referentIds ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>Choice id → option id; a choice not listed takes its first guess.</summary>
    public IReadOnlyDictionary<string, string> Selection { get; }

    /// <summary>Noun → the referent it introduced on the first pass.</summary>
    public Dictionary<string, string> ReferentIds { get; }

    public List<Choice> Choices { get; } = new();

    /// <summary>Whom each name in the sentence means, by the noun that carries it.</summary>
    public IReadOnlyDictionary<string, NameDecision> Names { get; init; } = new Dictionary<string, NameDecision>();
}

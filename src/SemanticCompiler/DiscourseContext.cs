namespace PrimeForge;

/// <summary>
/// State that carries across sentences of one text or conversation: who "I" and "you" are, which individuals
/// have been mentioned (discourse referents), and possessed referents ("Dustin's dog" is the same dog each time).
/// Referent ids are deterministic: {lemma}#{DiscourseId}.{n}.
/// </summary>
public class DiscourseContext
{
    public DiscourseContext(string discourseId, string speakerId = "speaker", string addresseeId = "addressee")
    {
        DiscourseId = discourseId;
        SpeakerId = speakerId;
        AddresseeId = addresseeId;
    }

    public string DiscourseId { get; }

    /// <summary>Node id for I / me / my (e.g. the user or the LLM that produced the text).</summary>
    public string SpeakerId { get; set; }

    /// <summary>Node id for you / your.</summary>
    public string AddresseeId { get; set; }

    /// <summary>Display name for the speaker node ("I", or the quoted speaker inside direct speech).</summary>
    public string SpeakerName { get; set; } = "I";

    /// <summary>Display name for the addressee node ("you", or who the conversation's other party is).</summary>
    public string AddresseeName { get; set; } = "you";

    public int ReferentCount { get; private set; }
    public int SentenceCount { get; set; }

    /// <summary>Mentions in order (most recent last), used for pronoun and definite-description resolution.</summary>
    public List<DiscourseReferent> Mentions { get; } = new();

    /// <summary>possessorId|lemma → referent id.</summary>
    public Dictionary<string, string> PossessedReferents { get; } = new(StringComparer.Ordinal);

    public string NextReferentId(string lemma) => $"{SemanticNode.BuildId(lemma)}#{DiscourseId}.{++ReferentCount}";

    /// <summary>The sentence before the current one (pronouns prefer antecedents from the current and previous sentence).</summary>
    public string? PreviousSentenceId { get; private set; }

    public string? CurrentSentenceId { get; private set; }

    public string NextSentenceId()
    {
        PreviousSentenceId = CurrentSentenceId;
        CurrentSentenceId = $"{DiscourseId}.s{++SentenceCount}";
        return CurrentSentenceId;
    }

    /// <summary>
    /// An independent copy: reading into it resolves pronouns and definite descriptions exactly as the conversation
    /// would, without adding mentions, referents or sentences to the conversation itself (used to read questions).
    /// </summary>
    public DiscourseContext Snapshot()
    {
        var copy = new DiscourseContext(DiscourseId, SpeakerId, AddresseeId)
        {
            SpeakerName = SpeakerName,
            AddresseeName = AddresseeName,
            ReferentCount = ReferentCount,
            SentenceCount = SentenceCount,
            PreviousSentenceId = PreviousSentenceId,
            CurrentSentenceId = CurrentSentenceId
        };
        copy.Mentions.AddRange(Mentions.Select(m => m.Copy()));
        foreach (var (key, id) in PossessedReferents) copy.PossessedReferents[key] = id;
        return copy;
    }
}

public class DiscourseReferent
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Lemma { get; set; } = string.Empty;
    public EdgeScope Scope { get; set; }
    public bool Plural { get; set; }
    public bool Proper { get; set; }
    public bool Person { get; set; }

    /// <summary>Mentioned as a subject (the most salient antecedent for pronouns).</summary>
    public bool Subject { get; set; }

    /// <summary>
    /// Grammatical gender established by the text's own RG Tree features (a pronoun used for it, or a noun like
    /// "sister" describing it). Null until the text says; names are never used to guess it.
    /// </summary>
    public string? Gender { get; set; }

    public string SentenceId { get; set; } = string.Empty;

    public DiscourseReferent Copy() => (DiscourseReferent)MemberwiseClone();
}

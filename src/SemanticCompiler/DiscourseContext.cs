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

    /// <summary>What is being attended to right now: about seven things.</summary>
    public Focus Focus { get; private set; } = new();

    /// <summary>The latest facts of this text, some of which may not be in memory yet.</summary>
    public List<SaidFact> Said { get; } = new();

    /// <summary>Whom a name means throughout this text, when that was settled before reading it (a document).</summary>
    public Dictionary<string, string> NameBindings { get; } = new(StringComparer.Ordinal);

    /// <summary>What the text is about, when it has a title: a pronoun that seems to mean it does.</summary>
    public IReadOnlySet<string> Topic { get; set; } = new HashSet<string>();

    /// <summary>The pass over the current sentence: which reading to take, and where the choices it meets are noted. Null: take first guesses.</summary>
    public ReadingPass? Pass { get; set; }

    /// <summary>Keeps ids apart: what another copy of this discourse has numbered is not numbered again here.</summary>
    public void CountFrom(DiscourseContext other) => ReferentCount = Math.Max(ReferentCount, other.ReferentCount);

    public string NextReferentId(string lemma) => $"{SemanticNode.BuildId(lemma)}#{DiscourseId}.{++ReferentCount}";

    /// <summary>The sentence before the current one (pronouns prefer antecedents from the current and previous sentence).</summary>
    public string? PreviousSentenceId { get; private set; }

    public string? CurrentSentenceId { get; private set; }

    public string NextSentenceId()
    {
        PreviousSentenceId = CurrentSentenceId;
        Focus.Next();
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
            CurrentSentenceId = CurrentSentenceId,
            Topic = Topic,
            Focus = Focus.Copy()
        };
        copy.Said.AddRange(Said);
        foreach (var (name, id) in NameBindings) copy.NameBindings[name] = id;
        copy.Mentions.AddRange(Mentions.Select(m => m.Copy()));
        foreach (var (key, id) in PossessedReferents) copy.PossessedReferents[key] = id;
        return copy;
    }

    public void Note(IEnumerable<SaidFact> facts)
    {
        Said.AddRange(facts);
        if (Said.Count > MostSaid) Said.RemoveRange(0, Said.Count - MostSaid);
    }

    private const int MostSaid = 400;

    /// <summary>
    /// A person said whom an open word meant ("{sentence}|{choice}"): from here on the conversation knows, and the next
    /// "he" or "Dustin" is read from there.
    /// </summary>
    public void Settle(string openIn, string chosen, string label)
    {
        if (Mentions.LastOrDefault(m => m.OpenIn == openIn) is not { } guess) return;
        var others = guess.Alternatives.Append(guess.Id).Where(id => id != chosen).ToHashSet(StringComparer.Ordinal);
        var meant = Mentions.FirstOrDefault(m => m.Id == chosen);
        var settled = guess.Copy();
        (settled.Id, settled.Name, settled.Lemma) = (chosen, meant?.Name ?? guess.Name, meant?.Lemma ?? guess.Lemma);
        (settled.Alternatives, settled.OpenIn, settled.Ghost, settled.GuessedGender) = (new List<string>(), null, false, null);
        settled.Gender = guess.GuessedGender ?? meant?.Gender ?? guess.Gender;
        settled.Label = meant?.Label ?? (settled.Proper ? label : null);
        Mentions.RemoveAll(m => m.Id == chosen || m.Ghost && others.Contains(m.Id));
        if (guess.Id != chosen)
        {
            // The guess goes back to where it stood before this sentence
            (guess.Alternatives, guess.OpenIn, guess.GuessedGender) = (new List<string>(), null, null);
            if (guess.HeardBefore == null) Mentions.Remove(guess);
            else guess.SentenceId = guess.HeardBefore;
            Focus.Release(guess.Id, 1);
        }
        Mentions.Add(settled);
        Focus.Touch(chosen, settled.Name, 1, SentenceCount);
    }

    /// <summary>What was taken for one turns out to be another.</summary>
    public void Rename(string from, string to)
    {
        foreach (var m in Mentions)
        {
            if (m.Id == from) m.Id = to;
            m.Alternatives = m.Alternatives.Select(id => id == from ? to : id).Where(id => id != m.Id).Distinct().ToList();
        }
        foreach (var later in Mentions.Where(m => m.Id == to).SkipLast(1).ToList()) Mentions.Remove(later);
        foreach (var (key, id) in PossessedReferents.ToList())
        {
            if (id == from) PossessedReferents[key] = to;
            if (!key.StartsWith(from + "|", StringComparison.Ordinal)) continue;
            PossessedReferents.Remove(key);
            PossessedReferents[to + key[from.Length..]] = id == from ? to : id;
        }
        foreach (var (name, id) in NameBindings.ToList()) if (id == from) NameBindings[name] = to;
        for (var i = 0; i < Said.Count; i++)
            Said[i] = new SaidFact(Said[i].From == from ? to : Said[i].From, Said[i].Type, Said[i].To == from ? to : Said[i].To);
        Focus.Rename(from, to);
    }
}

/// <summary>One fact of the text being read, by node ids.</summary>
public record SaidFact(string From, string Type, string To);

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

    /// <summary>The gender an open pronoun was guessed to give it: it steers later guesses and settles nothing.</summary>
    public string? GuessedGender { get; set; }

    public string SentenceId { get; set; } = string.Empty;

    /// <summary>Last named as a place ("in Ohio"): not a he or a she.</summary>
    public bool Place { get; set; }

    /// <summary>
    /// The last mention was a pronoun that could also have meant these: the next pronoun is no surer than that one was.
    /// </summary>
    public List<string> Alternatives { get; set; } = new();

    /// <summary>The open choice ("{sentence}|{choice}") the last mention came from.</summary>
    public string? OpenIn { get; set; }

    /// <summary>Never mentioned for sure: only what an open name might have meant.</summary>
    public bool Ghost { get; set; }

    /// <summary>The sentence it was last mentioned in before the open one.</summary>
    public string? HeardBefore { get; set; }

    /// <summary>For one of several who share a name: "Dustin (doctor, Ohio)".</summary>
    public string? Label { get; set; }

    public DiscourseReferent Copy() => (DiscourseReferent)MemberwiseClone();
}

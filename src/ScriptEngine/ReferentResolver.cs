namespace PrimeForge;

public enum NounSlot { Subject, Object, IndirectObject, Complement, PrepositionObject, Possessor, Than, Appositive }

/// <summary>A noun resolved to a graph node.</summary>
public class ResolvedNode
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Lemma { get; set; } = string.Empty;
    public EdgeScope Scope { get; set; }
    public RgNoun? Noun { get; set; }

    /// <summary>For "another dog": the dog mentioned before.</summary>
    public string? PreviousSameLemmaId { get; set; }

    /// <summary>How the node was chosen (proper-noun, pronoun→Dustin, new-referent, generic, definite→dog#d.1 ...).</summary>
    public string Resolution { get; set; } = string.Empty;
}

/// <summary>Facts about the clause that decide whether its nouns are about individuals or kinds.</summary>
public class ClauseReading
{
    public bool Generic { get; set; }
    public bool IsBe { get; set; }
    public string VerbLemma { get; set; } = string.Empty;

    /// <summary>Verb of an infinitive complement ("started to rain" → rain).</summary>
    public string ComplementVerbLemma { get; set; } = string.Empty;

    public string Tense { get; set; } = string.Empty;
    public string Aspect { get; set; } = string.Empty;

    /// <summary>What the clause's subjects resolved to: an object pronoun in the same clause cannot mean them.</summary>
    public HashSet<string> SubjectIds { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Deterministic reference resolution:
///   proper nouns → their own Instance node (Sundance → sundance);
///   I / you → the discourse speaker / addressee;
///   he / she / it / they / this → the most recent compatible mention;
///   "the dog", "Dustin's dog" → the referent already introduced, else a new one;
///   "a dog" in an episodic clause → a new Instance referent dog#{discourse}.{n} (plus IS dog#… → dog);
///   predicate nominals ("is a dog"), generic subjects ("Dogs bark", "A dog has legs") and kind-level objects → the Typical concept.
/// </summary>
public class ReferentResolver
{
    private static readonly HashSet<string> GenericQuantifiers = new(StringComparer.Ordinal) { "ALL", "SOME", "MANY", "MUCH", "FEW", "LITTLE" };
    private static readonly HashSet<string> PossessionVerbs = new(StringComparer.OrdinalIgnoreCase) { "have", "own", "possess", "get", "buy", "find", "lose" };
    private static readonly HashSet<string> WeatherVerbs = new(StringComparer.OrdinalIgnoreCase) { "rain", "snow", "hail", "thunder", "drizzle", "pour", "storm" };

    private readonly DiscourseContext _context;
    private readonly string _sentenceId;
    private readonly Dictionary<string, ResolvedNode> _byNodeId = new(StringComparer.Ordinal);

    public ReferentResolver(DiscourseContext context, string sentenceId)
    {
        _context = context;
        _sentenceId = sentenceId;
    }

    /// <summary>New referents introduced while resolving: each needs an IS edge to its kind.</summary>
    public List<ResolvedNode> NewReferents { get; } = new();

    public static bool IsGenericSubject(RgNoun subject) =>
        !subject.IsProperNoun && !subject.IsPronoun && !subject.Definite && subject.Possessor == null
        && (subject.IsPlural && subject.Determiner == null
            || subject.Determiner is "a" or "an"
            || subject.Quantifier != null && GenericQuantifiers.Contains(subject.Quantifier)
            || subject.Determiner == null && subject.Quantifier == null);

    public ResolvedNode Resolve(RgNoun noun, NounSlot slot, ClauseReading clause)
    {
        if (noun.NodeId.Length > 0 && _byNodeId.TryGetValue(noun.NodeId, out var known))
        {
            if (slot == NounSlot.Subject) clause.SubjectIds.Add(known.Id);
            return new ResolvedNode { Id = known.Id, Name = known.Name, Lemma = known.Lemma, Scope = known.Scope, Noun = noun, Resolution = known.Resolution + " (shared)" };
        }

        var resolved = ResolveFresh(noun, slot, clause);
        if (slot == NounSlot.Subject) clause.SubjectIds.Add(resolved.Id);
        resolved.Noun = noun;
        if (noun.NodeId.Length > 0) _byNodeId[noun.NodeId] = resolved;
        Remember(resolved, noun, slot);
        return resolved;
    }

    private ResolvedNode ResolveFresh(RgNoun noun, NounSlot slot, ClauseReading clause)
    {
        if (noun.Deixis == "speaker")
            return new ResolvedNode { Id = _context.SpeakerId, Name = _context.SpeakerName, Lemma = "I", Scope = EdgeScope.Instance, Resolution = "deixis:speaker" };
        if (noun.Deixis == "addressee")
            return new ResolvedNode { Id = _context.AddresseeId, Name = _context.AddresseeName, Lemma = "you", Scope = EdgeScope.Instance, Resolution = "deixis:addressee" };

        if (noun.PrimeConcept != null)
            return Typical(noun.PrimeConcept, "prime-concept");

        // "which dog", "what color", "how many cats": the individual (or kind, or value) the question asks for
        if (noun.WhWord != null)
            return NewReferent(noun.Lemma, $"wh:{noun.WhWord}");

        if (noun.IsProperNoun)
            return new ResolvedNode { Id = SemanticNode.BuildId(noun.Lemma), Name = noun.Lemma, Lemma = noun.Lemma, Scope = EdgeScope.Instance, Resolution = "proper-noun" };

        // Dummy subject of weather verbs: "it rains", "it started to rain"
        if (noun.IsPronoun && noun.Lemma == "it" && slot == NounSlot.Subject
            && (WeatherVerbs.Contains(clause.VerbLemma) || WeatherVerbs.Contains(clause.ComplementVerbLemma)))
            return Typical("weather", "expletive-it");

        if (noun.IsPronoun || noun.Lemma is "this" or "that" && noun.Determiner == null && noun.Modifiers.Count == 0)
            return ResolvePronoun(noun, slot, clause);

        var lemma = noun.Lemma;

        // "the same", "the other", "some": no noun of their own to introduce a referent for
        if (noun.Headless) return Typical(lemma, "headless");

        // "another dog" is a new individual distinct from the last dog
        if (noun.Quantifier == "OTHER")
        {
            var previous = LastMention(m => m.Lemma == lemma && m.Scope == EdgeScope.Instance);
            var other = NewReferent(lemma, "other");
            other.PreviousSameLemmaId = previous?.Id;
            return other;
        }

        if (slot == NounSlot.Complement && clause.IsBe && !noun.Definite)
            return Typical(lemma, "predicate-nominal");

        if (slot == NounSlot.Than && !noun.Definite && noun.Possessor == null)
            return Typical(lemma, "comparison-standard");

        // "my sister Anna": the description names a kind the head belongs to
        if (slot == NounSlot.Appositive) return Typical(lemma, "appositive");

        if (noun.Partitive) return NewReferent(lemma, "partitive");

        if (noun.Possessor != null)
        {
            var possessorId = Resolve(noun.Possessor, NounSlot.Possessor, clause).Id;
            var key = $"{possessorId}|{lemma}";
            if (_context.PossessedReferents.TryGetValue(key, out var existing))
                return new ResolvedNode { Id = existing, Name = lemma, Lemma = lemma, Scope = EdgeScope.Instance, Resolution = $"possessed:{key}" };
            var possessed = NewReferent(lemma, $"possessed:{key}");
            _context.PossessedReferents[key] = possessed.Id;
            return possessed;
        }

        if (noun.Definite)
        {
            var antecedent = LastMention(m => m.Lemma == lemma && m.Scope == EdgeScope.Instance);
            if (antecedent != null)
                return new ResolvedNode { Id = antecedent.Id, Name = lemma, Lemma = lemma, Scope = EdgeScope.Instance, Resolution = $"definite→{antecedent.Id}" };
            return NewReferent(lemma, "definite-new");
        }

        if (slot == NounSlot.Subject && (clause.Generic || noun.Quantifier != null && GenericQuantifiers.Contains(noun.Quantifier)))
            return Typical(lemma, "generic-subject");

        if (clause.Generic && slot != NounSlot.Subject)
            return Typical(lemma, "generic-clause");

        // Kind-level objects: "Dustin likes dogs", "Sundance eats meat" (present simple, not possession)
        var bare = noun.Determiner == null && noun.Quantifier == null;
        if (bare && slot is NounSlot.Object or NounSlot.PrepositionObject && clause.Tense == "present" && clause.Aspect == "simple"
            && !PossessionVerbs.Contains(clause.VerbLemma) && !clause.IsBe)
            return Typical(lemma, "kind-object");

        return NewReferent(lemma, "new-referent");
    }

    /// <summary>
    /// Agreement comes from the RG Tree: the pronoun's Gender and Number must agree with what the text has established
    /// for the antecedent (a referent established as feminine is never the antecedent of a masculine pronoun).
    /// Among agreeing candidates, tried in order from most recent to oldest: recent subjects first (the subject of the
    /// current or previous sentence is the most salient antecedent); neuter prefers unnamed things over names.
    /// A plain object pronoun never means its own clause's subject: "Penguins catch fish and eat them" eats the fish
    /// ("themselves" is how English says the other).
    /// </summary>
    private ResolvedNode ResolvePronoun(RgNoun noun, NounSlot slot, ClauseReading clause)
    {
        var lemma = noun.Lemma.ToLowerInvariant();
        var text = noun.Text.ToLowerInvariant();
        var disjoint = slot is NounSlot.Object or NounSlot.IndirectObject && !text.EndsWith("self") && !text.EndsWith("selves");
        bool Recent(DiscourseReferent m) => m.SentenceId == _sentenceId || m.SentenceId == _context.PreviousSentenceId;
        bool Agrees(DiscourseReferent m) => noun.Gender == null || m.Gender == null || m.Gender == noun.Gender;

        var preferences = (noun.IsPlural, noun.Gender) switch
        {
            (true, _) => new Func<DiscourseReferent, bool>[] { m => m.Plural && m.Subject && Recent(m), m => m.Plural, _ => true },
            (false, "masculine" or "feminine") => new Func<DiscourseReferent, bool>[]
            {
                m => m.Scope == EdgeScope.Instance && (m.Person || m.Proper) && Agrees(m) && m.Subject && Recent(m),
                m => m.Scope == EdgeScope.Instance && (m.Person || m.Proper) && Agrees(m)
            },
            (false, "neuter") => new Func<DiscourseReferent, bool>[]
            {
                m => m.Scope == EdgeScope.Instance && !m.Person && !m.Proper && Agrees(m) && m.Subject && Recent(m),
                m => m.Scope == EdgeScope.Instance && !m.Person && !m.Proper && Agrees(m),
                m => m.Scope == EdgeScope.Instance && !m.Person && Agrees(m),
                m => !m.Person && Agrees(m)
            },
            _ => new Func<DiscourseReferent, bool>[] { m => m.Scope == EdgeScope.Instance && Agrees(m), _ => true }
        };
        var antecedent = preferences
            .Select(prefer => LastMention(m => prefer(m) && !(disjoint && clause.SubjectIds.Contains(m.Id))))
            .FirstOrDefault(m => m != null);
        if (antecedent != null)
            return new ResolvedNode { Id = antecedent.Id, Name = antecedent.Name, Lemma = antecedent.Lemma, Scope = antecedent.Scope, Resolution = $"pronoun:{lemma}→{antecedent.Id}" };
        return NewReferent(lemma, "pronoun-unresolved");
    }

    private ResolvedNode Typical(string lemma, string why) =>
        new() { Id = SemanticNode.BuildId(lemma), Name = lemma, Lemma = lemma, Scope = EdgeScope.Typical, Resolution = why };

    private ResolvedNode NewReferent(string lemma, string why)
    {
        var node = new ResolvedNode { Id = _context.NextReferentId(lemma), Name = lemma, Lemma = lemma, Scope = EdgeScope.Instance, Resolution = why };
        NewReferents.Add(node);
        return node;
    }

    private DiscourseReferent? LastMention(Func<DiscourseReferent, bool> predicate)
    {
        for (var i = _context.Mentions.Count - 1; i >= 0; i--)
        {
            if (predicate(_context.Mentions[i])) return _context.Mentions[i];
        }
        return null;
    }

    private void Remember(ResolvedNode node, RgNoun noun, NounSlot slot)
    {
        if (node.Resolution.StartsWith("deixis") || node.Resolution == "prime-concept") return;
        var previous = _context.Mentions.LastOrDefault(m => m.Id == node.Id);
        _context.Mentions.RemoveAll(m => m.Id == node.Id);
        _context.Mentions.Add(new DiscourseReferent
        {
            Id = node.Id,
            Name = node.Name,
            Lemma = node.Lemma,
            Scope = node.Scope,
            Plural = noun.IsPronoun ? previous?.Plural ?? noun.IsPlural : noun.IsPlural,
            Proper = noun.IsProperNoun || previous?.Proper == true,
            Person = previous?.Person == true || Lexicon.InNounClass(node.Lemma, "person") || noun.Gender is "masculine" or "feminine",
            // A subject named again as a possessor ("Penguins use their flippers") stays the salient antecedent
            Subject = slot == NounSlot.Subject || previous is { Subject: true } && (previous.SentenceId == _sentenceId || previous.SentenceId == _context.PreviousSentenceId),
            SentenceId = _sentenceId,
            // The first gender the text establishes sticks; mentions without one (names, "the dog") add nothing
            Gender = previous?.Gender ?? noun.Gender
        });
    }
}

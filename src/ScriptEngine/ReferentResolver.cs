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

    /// <summary>Who else a pronoun could mean, when nothing in the text decides it.</summary>
    public List<string> Alternatives { get; set; } = new();

    /// <summary>The open choice it came from, and how to name it when others share its name.</summary>
    public string? OpenIn { get; set; }
    public string? Label { get; set; }

    /// <summary>For an open name: how each of the others is told apart.</summary>
    public Dictionary<string, string> OtherLabels { get; set; } = new();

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

    /// <summary>Nouns named as a place or a destination: "in Ohio", "moved to Texas".</summary>
    public HashSet<string> PlaceNouns { get; } = new(StringComparer.Ordinal);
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
        Remember(resolved, noun, slot, clause.PlaceNouns.Contains(noun.NodeId));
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
            return NewReferent(noun.Lemma, $"wh:{noun.WhWord}", noun);

        if (noun.IsProperNoun) return ResolveName(noun);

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
            var other = NewReferent(lemma, "other", noun);
            other.PreviousSameLemmaId = previous?.Id;
            return other;
        }

        if (slot == NounSlot.Complement && clause.IsBe && !noun.Definite)
            return Typical(lemma, "predicate-nominal");

        if (slot == NounSlot.Than && !noun.Definite && noun.Possessor == null)
            return Typical(lemma, "comparison-standard");

        // "my sister Anna": the description names a kind the head belongs to
        if (slot == NounSlot.Appositive) return Typical(lemma, "appositive");

        if (noun.Partitive) return NewReferent(lemma, "partitive", noun);

        if (noun.Possessor != null)
        {
            var possessorId = Resolve(noun.Possessor, NounSlot.Possessor, clause).Id;
            var key = $"{possessorId}|{lemma}";
            if (_context.PossessedReferents.TryGetValue(key, out var existing))
                return new ResolvedNode { Id = existing, Name = lemma, Lemma = lemma, Scope = EdgeScope.Instance, Resolution = $"possessed:{key}" };
            var possessed = NewReferent(lemma, $"possessed:{key}", noun);
            _context.PossessedReferents[key] = possessed.Id;
            return possessed;
        }

        if (noun.Definite)
        {
            var antecedent = LastMention(m => m.Lemma == lemma && m.Scope == EdgeScope.Instance);
            if (antecedent != null)
                return new ResolvedNode { Id = antecedent.Id, Name = lemma, Lemma = lemma, Scope = EdgeScope.Instance, Resolution = $"definite→{antecedent.Id}" };
            return NewReferent(lemma, "definite-new", noun);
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

        return NewReferent(lemma, "new-referent", noun);
    }

    /// <summary>
    /// A name means whom it was decided to mean before the sentence was read (IdentityService). Read without memory, it
    /// means whoever this text last called that.
    /// </summary>
    private ResolvedNode ResolveName(RgNoun noun)
    {
        // "a different Dustin": different from the other one, which is no fact about him
        noun.Modifiers.RemoveAll(m => m.Text.ToLowerInvariant() is "different" or "other");
        var node = new ResolvedNode { Name = noun.Lemma, Lemma = noun.Lemma, Scope = EdgeScope.Instance, Resolution = "proper-noun" };
        if (_context.Pass is not { } pass || !pass.Names.TryGetValue(noun.NodeId, out var decision))
        {
            node.Id = _context.Mentions.LastOrDefault(m => m.Proper && !m.Ghost && m.Name == noun.Lemma)?.Id ?? SemanticNode.BuildId(noun.Lemma);
            return node;
        }
        node.Id = decision.Id;
        if (decision.Choice == null) return node;

        var choice = pass.Choices.FirstOrDefault(c => c.Id == decision.Choice.Id);
        if (choice == null)
        {
            choice = decision.Choice.Copy();
            if (pass.Selection.TryGetValue(choice.Id, out var selected)) choice.Chosen = selected;
            pass.Choices.Add(choice);
        }
        node.Id = choice.Chosen;
        node.Resolution = $"name:{choice.Rule}";
        if (choice.Options.Count > 1 || choice.Status == ChoiceStatuses.Open) node.Label = choice.TextOf(node.Id);
        if (choice.Status != ChoiceStatuses.Open) return node;
        node.OpenIn = $"{_sentenceId}|{choice.Id}";
        foreach (var other in choice.Options.Where(o => o.Id != node.Id))
        {
            node.Alternatives.Add(other.Id);
            node.OtherLabels[other.Id] = other.Text;
        }
        return node;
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
                m => m.Scope == EdgeScope.Instance && (m.Person || m.Proper && !m.Place) && Agrees(m) && m.Subject && Recent(m),
                m => m.Scope == EdgeScope.Instance && (m.Person || m.Proper && !m.Place) && Agrees(m)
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
        // Guesses stay consistent: after "she" was guessed to be Anna, "him" is guessed to be someone else
        bool FitsGuess(DiscourseReferent m) => noun.Gender == null || m.GuessedGender == null || m.GuessedGender == noun.Gender;
        var antecedent = new Func<DiscourseReferent, bool>[] { FitsGuess, _ => true }
            .SelectMany(fits => preferences.Select(prefer => LastMention(m => fits(m) && prefer(m) && !(disjoint && clause.SubjectIds.Contains(m.Id)))))
            .FirstOrDefault(m => m != null);
        if (antecedent != null)
        {
            var rivals = Rivals(antecedent, noun, m => !(disjoint && clause.SubjectIds.Contains(m.Id)) && Agrees(m));
            var alike = $"{noun.Gender}|{noun.Number}";
            // "She said she was tired": the same word again in one sentence means the same one, if it can
            if (_openPronouns.TryGetValue(alike, out var same) && rivals.Append(antecedent).FirstOrDefault(m => m.Id == same) is { } repeated)
                return Taken(lemma, repeated, rivals.Append(antecedent).Where(m => m.Id != same));
            if (rivals.Count > 0 && _context.Pass is { } pass)
            {
                // "Penguins have flippers. They eat fish.": a text about a kind goes on about that kind
                var titled = _context.Topic.Contains(antecedent.Id);
                var topic = titled || slot == NounSlot.Subject && antecedent.Subject && antecedent.Scope == EdgeScope.Typical;
                var choice = new Choice
                {
                    Status = topic ? ChoiceStatuses.Rule : ChoiceStatuses.Open,
                    Id = $"pronoun:{noun.NodeId}", Kind = ChoiceKinds.Pronoun, Words = text, Chosen = antecedent.Id,
                    Rule = titled ? "it is what the text is about" : topic ? "a text about a kind goes on about it" : antecedent.Subject ? "the subject comes first" : "the last one mentioned comes first",
                    Options = rivals.Prepend(antecedent).Select(m => new ChoiceOption { Id = m.Id, Text = Named(m) }).ToList()
                };
                if (topic) rivals.Clear();
                // The same "he" as before, or the "he" of a Dustin nobody has told apart yet: one answer settles both
                else if (antecedent.OpenIn != null && rivals.All(m => antecedent.Alternatives.Contains(m.Id))) choice.Follows = antecedent.OpenIn;
                if (pass.Selection.TryGetValue(choice.Id, out var selected) && rivals.FirstOrDefault(m => m.Id == selected) is { } other)
                {
                    rivals = rivals.Where(m => m != other).Append(antecedent).ToList();
                    antecedent = other;
                    choice.Chosen = selected;
                }
                pass.Choices.Add(choice);
                if (!topic) _openPronouns[alike] = antecedent.Id;
                var taken = Taken(lemma, antecedent, rivals);
                if (!topic) taken.OpenIn = $"{_sentenceId}|{choice.Id}";
                return taken;
            }
            return Taken(lemma, antecedent, rivals);
        }
        return NewReferent(lemma, "pronoun-unresolved", noun);
    }

    /// <summary>In this sentence, what an open pronoun was taken to mean, by gender and number.</summary>
    private readonly Dictionary<string, string> _openPronouns = new(StringComparer.Ordinal);

    private static ResolvedNode Taken(string word, DiscourseReferent m, IEnumerable<DiscourseReferent> others) => new()
    {
        Id = m.Id, Name = m.Name, Lemma = m.Lemma, Scope = m.Scope, Resolution = $"pronoun:{word}→{m.Id}", Alternatives = others.Select(o => o.Id).ToList()
    };

    private string Named(DiscourseReferent m)
    {
        if (m.Label != null) return m.Label;
        if (!m.Proper) return m.Id == m.Lemma || !m.Id.Contains('#') ? m.Name : $"the {m.Name}";
        if (_context.Mentions.Count(o => o.Proper && o.Name == m.Name) < 2) return m.Name;
        // Two of one name in this text: by what the text said of them
        var told = _context.Said.Where(f => f.From == m.Id && f.Type is "IS" or "BE_SOMEWHERE" or "DESCRIPTOR").Select(f => f.To.Split('#')[0]).Distinct().Take(2).ToList();
        return told.Count > 0 ? $"{m.Name} ({string.Join(", ", told)})" : m.Name;
    }

    /// <summary>
    /// The others a pronoun could as well mean: they agree with it, are the same sort of thing as the one taken (someone, a
    /// thing, several), and were mentioned no longer ago. Being the subject makes one likelier, not certain, so it does not
    /// rule the others out; a gender the text has established does. One taken from an open pronoun brings that pronoun's
    /// alternatives with it.
    /// </summary>
    private List<DiscourseReferent> Rivals(DiscourseReferent taken, RgNoun noun, Func<DiscourseReferent, bool> possible)
    {
        int Age(DiscourseReferent m) => m.SentenceId == _sentenceId ? 0 : m.SentenceId == _context.PreviousSentenceId ? 1 : 2;
        bool SameSort(DiscourseReferent m) => noun.IsPlural ? m.Plural && taken.Plural
            : m.Scope == taken.Scope && (noun.Gender is "masculine" or "feminine" ? m.Person || m.Proper && !m.Place
                : noun.Gender == "neuter" ? !m.Person && m.Proper == taken.Proper
                : true);
        bool Later(DiscourseReferent m) => Age(m) < Age(taken) || Age(m) == Age(taken)
            && (Age(m) < 2 || m.SentenceId == taken.SentenceId || _context.Mentions.IndexOf(m) > _context.Mentions.IndexOf(taken));
        // What the talk has mostly been about can be meant as well, though the last sentence was about another
        // (but not one of the same name: "another Dustin ... he" has just told them apart)
        bool Foremost(DiscourseReferent m) => m.Name != taken.Name && Age(taken) > 0 && Age(m) > 0 && m.Subject && !taken.Ghost && _context.Focus.Of(m.Id) >= _context.Focus.Of(taken.Id) && _context.Focus.Of(m.Id) > 0;
        // Inside the sentence that asks "which Dustin?", a reading has already answered it
        var answered = taken.OpenIn != null && taken.OpenIn.StartsWith($"{_sentenceId}|name:", StringComparison.Ordinal) ? taken.Alternatives : new List<string>();
        var established = noun.Gender != null && taken.Gender == noun.Gender;
        return _context.Mentions.AsEnumerable().Reverse()
            .Where(m => m.Id != taken.Id && !answered.Contains(m.Id) && possible(m) && SameSort(m) && !(established && m.Gender == null)
                && (Later(m) || Foremost(m) || taken.Alternatives.Contains(m.Id)))
            .ToList();
    }

    private ResolvedNode Typical(string lemma, string why) =>
        new() { Id = SemanticNode.BuildId(lemma), Name = lemma, Lemma = lemma, Scope = EdgeScope.Typical, Resolution = why };

    private ResolvedNode NewReferent(string lemma, string why, RgNoun noun)
    {
        // Every reading of a sentence speaks of the same individuals, whatever order it meets them in
        var ids = _context.Pass?.ReferentIds;
        if (ids == null || noun.NodeId.Length == 0 || !ids.TryGetValue(noun.NodeId, out var id))
        {
            id = _context.NextReferentId(lemma);
            if (ids != null && noun.NodeId.Length > 0) ids[noun.NodeId] = id;
        }
        var node = new ResolvedNode { Id = id, Name = lemma, Lemma = lemma, Scope = EdgeScope.Instance, Resolution = why };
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

    private void Remember(ResolvedNode node, RgNoun noun, NounSlot slot, bool place)
    {
        if (node.Resolution.StartsWith("deixis") || node.Resolution == "prime-concept") return;
        var previous = _context.Mentions.LastOrDefault(m => m.Id == node.Id);
        _context.Mentions.RemoveAll(m => m.Id == node.Id);
        // Whoever else an open name may have meant can be the next "he"
        foreach (var (id, label) in node.OtherLabels.Where(o => _context.Mentions.All(m => m.Id != o.Key)))
            _context.Mentions.Add(new DiscourseReferent
            {
                Id = id, Name = node.Name, Lemma = node.Lemma, Scope = node.Scope, Proper = true, Ghost = true, Label = label, Place = place,
                Subject = slot == NounSlot.Subject, SentenceId = _sentenceId
            });
        _context.Focus.Touch(node.Id, node.Name, slot == NounSlot.Subject ? 1.0 : 0.6, _context.SentenceCount);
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
            // (an open "she" is no evidence about the one it was guessed to be)
            Gender = previous?.Gender ?? (node.Alternatives.Count > 0 ? null : noun.Gender),
            GuessedGender = previous?.GuessedGender ?? (node.Alternatives.Count > 0 ? noun.Gender : null),
            Place = place,
            Alternatives = node.Alternatives,
            OpenIn = node.OpenIn,
            HeardBefore = previous is { Ghost: false } ? previous.OpenIn == null ? previous.SentenceId : previous.HeardBefore : null,
            Label = node.Label ?? previous?.Label
        });
    }
}

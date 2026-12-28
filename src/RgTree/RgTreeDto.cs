namespace PrimeForge;

/// <summary>Which change of a state a question asks about.</summary>
public static class Changes
{
    public const string Begin = "begin";
    public const string End = "end";
}

/// <summary>
/// Residential Grammar Tree for one clause: the canonical, purely syntactic input to Prime Scripts.
/// Subordinate, complement, infinitive, coordinate and relative clauses are nested in Clauses.
/// </summary>
public class RgTreeDto
{
    public string SentenceId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>declarative / interrogative / imperative.</summary>
    public string Mood { get; set; } = "declarative";

    /// <summary>root for the main clause; advcl / ccomp / xcomp / conj / relcl for nested clauses.</summary>
    public string Relation { get; set; } = "root";

    /// <summary>Subordinator or complementizer that introduced this clause (if, because, that, to, and...).</summary>
    public string? Marker { get; set; }

    public bool Existential { get; set; }

    /// <summary>A quoted utterance ("I am tired," said the boy): I / you refer to the quoted speaker and addressee.</summary>
    public bool DirectSpeech { get; set; }

    /// <summary>"Where was John before?": what was so before what is so now.</summary>
    public bool Earlier { get; set; }

    /// <summary>"When did John stop owning it?" asks when owning ended; "start", when it began (see Changes).</summary>
    public string? Change { get; set; }

    /// <summary>Wh-word of a question (where, who, what...).</summary>
    public string? WhWord { get; set; }

    public List<RgVerb> Verbs { get; set; } = new();
    public List<RgNoun> Subjects { get; set; } = new();
    public List<RgDirectObject> DirectObjects { get; set; } = new();
    public List<RgNoun> IndirectObjects { get; set; } = new();
    public List<RgComplement> Complements { get; set; } = new();
    public List<RgModifier> Modifiers { get; set; } = new();
    public List<RgPreposition> Prepositions { get; set; } = new();
    public List<RgTime> Times { get; set; } = new();
    public List<RgClause> Clauses { get; set; } = new();

    public IEnumerable<RgTreeDto> ClausesWith(string relation) => Clauses.Where(c => c.Relation == relation).Select(c => c.Tree);
}

public class RgVerb
{
    public string Text { get; set; } = string.Empty;
    public string Lemma { get; set; } = string.Empty;
    public string Tense { get; set; } = string.Empty;
    public string Aspect { get; set; } = string.Empty;
    public string Voice { get; set; } = string.Empty;
    public bool Negated { get; set; }

    /// <summary>"no longer", "not ... anymore": denied now, and so before.</summary>
    public bool Ceased { get; set; }
    public string? Modal { get; set; }

    /// <summary>CAN / MAYBE when the modal expresses a prime.</summary>
    public string? ModalPrime { get; set; }

    /// <summary>Semantic prime the verb expresses (THINK, MOVE, ...; DO for ordinary action verbs).</summary>
    public string Prime { get; set; } = string.Empty;

    public List<RgModifier> VerbModifiers { get; set; } = new();
}

public class RgNoun
{
    public string NodeId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Lemma { get; set; } = string.Empty;
    public string Number { get; set; } = string.Empty;
    public List<RgModifier> Modifiers { get; set; } = new();

    public string? Determiner { get; set; }
    public bool Definite { get; set; }
    public bool Demonstrative { get; set; }

    /// <summary>Quantifier prime carried by the determiner/number/pronoun: ONE, TWO, SOME, ALL, MANY, MUCH, FEW, LITTLE, OTHER, THE_SAME, THIS, MORE.</summary>
    public string? Quantifier { get; set; }

    /// <summary>no dog / nobody / nothing.</summary>
    public bool Negative { get; set; }

    /// <summary>Number word when the noun is counted: four (legs).</summary>
    public string? Count { get; set; }

    /// <summary>The head is an adjective or determiner standing in for a noun: "the same", "the other", "some".</summary>
    public bool Headless { get; set; }

    /// <summary>Description of a named head: "my sister Anna" → sister; "a dog named Rex" → (old) dog.</summary>
    public RgNoun? Appositive { get; set; }

    /// <summary>"one of the cats": a part of a group, so a new individual rather than the group itself.</summary>
    public bool Partitive { get; set; }

    /// <summary>
    /// Grammatical gender from the words themselves: masculine / feminine / neuter for he / she / it and for nouns like
    /// sister or boy; a named head takes its appositive's ("my sister Anna"). Null when the text has not said.
    /// Pronoun resolution uses this as an agreement constraint.
    /// </summary>
    public string? Gender { get; set; }

    public bool IsProperNoun { get; set; }
    public bool IsPronoun { get; set; }
    public int Person { get; set; }

    /// <summary>speaker (I, me, my) or addressee (you).</summary>
    public string? Deixis { get; set; }

    /// <summary>Indefinite pronouns and wh-words map to substantive prime concepts: someone, something, place, time.</summary>
    public string? PrimeConcept { get; set; }

    public string? WhWord { get; set; }

    /// <summary>Possessor from 's or a possessive pronoun: Dustin's dog, my dog.</summary>
    public RgNoun? Possessor { get; set; }

    /// <summary>Noun-attached prepositional phrases (the leg of the dog, a kind of animal).</summary>
    public List<RgPreposition> Prepositions { get; set; } = new();

    /// <summary>Shared with another clause (inherited subject of xcomp / conj / relcl).</summary>
    public bool Inherited { get; set; }

    public bool IsPlural => Number == "plural";
}

public class RgDirectObject : RgNoun { }

public class RgComplement : RgNoun
{
    /// <summary>Adjective complement (is big) rather than noun complement (is a dog).</summary>
    public bool IsAdjective { get; set; }

    /// <summary>comparative / superlative.</summary>
    public string? Degree { get; set; }

    /// <summary>Standard of comparison: bigger than Felix.</summary>
    public RgNoun? Than { get; set; }

    public List<string> Intensifiers { get; set; } = new();
}

public class RgModifier
{
    public string Text { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty; // adjective, adverb, time, place, modal, manner, intensifier, wh
    public string Lemma { get; set; } = string.Empty;
    public string? Degree { get; set; }
    public List<string> Intensifiers { get; set; } = new();
}

public class RgPreposition
{
    public string Preposition { get; set; } = string.Empty;
    public RgNoun? Object { get; set; }

    /// <summary>verb, noun, or complement.</summary>
    public string AttachedTo { get; set; } = "verb";
}

public class RgTime
{
    public string Text { get; set; } = string.Empty;

    /// <summary>Canonical key: now, yesterday, a long time, for some time, moment, last week, ...</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>before / after / now / duration / habitual / point (relative to the moment of speaking).</summary>
    public string Relation { get; set; } = "point";
}

public class RgClause
{
    public string Relation { get; set; } = string.Empty;
    public string? Marker { get; set; }

    /// <summary>For relative clauses: the NodeId of the noun the clause modifies.</summary>
    public string? AttachedToNodeId { get; set; }

    public RgTreeDto Tree { get; set; } = new();
}

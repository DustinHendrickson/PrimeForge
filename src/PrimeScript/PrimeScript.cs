namespace PrimeForge;

/// <summary>
/// A deterministic semantics rule: when every Condition holds for a clause's RG Tree, its Actions write meaning.
/// Scripts are data (see prime-scripts.json) so coverage grows by editing rules and their Examples, not code.
/// </summary>
public class PrimeScript
{
    public string ScriptId { get; set; } = string.Empty;

    /// <summary>The NSM semantic prime this script implements (see NsmPrimes); empty for support scripts.</summary>
    public string PrimeType { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    /// <summary>0 = operators (NOT, MAYBE, IF, VERY, quantifiers, content wrappers); 1 = relations; 2 = clause links.</summary>
    public int Phase { get; set; } = 1;

    /// <summary>Scripts that do not run when this one fires (e.g. KIND overrides IS for kind-to-kind statements).</summary>
    public List<string> Overrides { get; set; } = new();

    /// <summary>
    /// Lexical facts about word meanings (a man is someone, hair is part of a body) hold whatever the clause says,
    /// so clause operators (NOT, IF, THINK...) never wrap them.
    /// </summary>
    public bool Lexical { get; set; }

    /// <summary>
    /// The relation is read off a noun phrase ("Dustin's hair", "the big dog", "the leg of the dog"). When that phrase
    /// refers (definite, possessed, named; not the predicate), the relation is taken for granted rather than asserted:
    /// the clause's NOT, MAYBE and CAN do not reach it ("Dustin's hair is not black" still says Dustin has hair).
    /// Questions, reports and hypotheticals still wrap it. Descriptors need no flag: an adjective inside a referring
    /// phrase ("the big dog") is always taken for granted.
    /// </summary>
    public bool Presupposed { get; set; }

    public List<Condition> Conditions { get; set; } = new();
    public List<Action> Actions { get; set; } = new();

    /// <summary>Sentences that must produce (Expect) or must not produce (Reject) Prime Story Storage lines.</summary>
    public List<ScriptExample> Examples { get; set; } = new();
}

/// <summary>
/// One test against a clause. Test names the check (see ScriptEngine.ConditionHolds); the other fields parameterise it.
/// Nouns, adjectives and prepositions that satisfy a condition are remembered as "matched" for the actions.
/// </summary>
public class Condition
{
    public string Test { get; set; } = string.Empty;
    public string? SubjectType { get; set; }
    public string? ComplementType { get; set; }
    public bool? ComplementIsNoun { get; set; }
    public bool? ObjectIsThing { get; set; }
    public bool? ModifierIsAdjective { get; set; }
    public bool? PrepositionOf { get; set; }
    public bool? SubjectIsThing { get; set; }

    /// <summary>Words, primes, markers or keys the test accepts.</summary>
    public List<string> Lemmas { get; set; } = new();

    /// <summary>Which slot to test: subject, object, complement, indirect_object, pobj, possessor, any.</summary>
    public string? Role { get; set; }

    /// <summary>Extra parameter (noun class name, deixis, time relation, scope...).</summary>
    public string? Value { get; set; }

    /// <summary>Inverts the test.</summary>
    public bool Negate { get; set; }
}

/// <summary>
/// One semantic write. Exactly one of CreateRelation / CreateDescriptor / Operator / SetStoryPrime is normally set.
/// From / To / CreateDescriptor / Desc are references resolved against the clause:
///   subject, object, indirect_object, complement (noun), adjective (adjective complement), modifier (a thing's adjectives),
///   adjective_owner (the thing an adjective describes), pobj:in,inside (objects of those prepositions), possessor/possessed,
///   of_head/of_object, than, matched, matched:subject, matched:object, matched_typical, previous_same_lemma,
///   story, clause:&lt;marker or relation&gt;, time, verb, object_or_story, first_subject, other_subjects,
///   #literal (a Typical concept), @speaker, @addressee, @here.
/// CreateRelation may use placeholders {verb}, {adjective}, {prep}.
/// </summary>
public class Action
{
    public string? CreateRelation { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public bool Provenance { get; set; } = false;
    public string? CreateDescriptor { get; set; }
    public string? Desc { get; set; }

    /// <summary>Wraps this action's relation type: VERY → VERY(DESCRIPTOR).</summary>
    public string? Wrap { get; set; }

    /// <summary>Registers an operator prime that wraps other relations (NOT, MAYBE, CAN, IF, THINK, SAY, WANT, VERY, SOME...).</summary>
    public string? Operator { get; set; }

    /// <summary>
    /// Where Operator applies: self (this clause), content (complement/infinitive clauses), marker:if (child clauses with that marker),
    /// intensifier (adjectives carrying the matched intensifiers), from:matched (relations whose From is a matched noun).
    /// </summary>
    public string? OperatorScope { get; set; }

    /// <summary>Sets the prime of this clause's StoryInstance (THINK, SAY, MOVE...).</summary>
    public string? SetStoryPrime { get; set; }
}

public class ScriptExample
{
    public string Sentence { get; set; } = string.Empty;

    /// <summary>Prime Story Storage lines that must be present, e.g. "IS: {Dustin, human}".</summary>
    public List<string> Expect { get; set; } = new();

    /// <summary>Lines that must not be present (e.g. a negated fact must not appear un-negated).</summary>
    public List<string> Reject { get; set; } = new();
}

/// <summary>A prime molecule: a verb decomposed into prime-level relations (WALK = MOVE + legs + ground contact).</summary>
public class PrimeMolecule
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<string> Verbs { get; set; } = new();
    public List<MoleculeComponent> Components { get; set; } = new();
    public List<ScriptExample> Examples { get; set; } = new();
}

public class MoleculeComponent
{
    public string Relation { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;

    /// <summary>
    /// For a component that is a state (HAS, NOT(HAS), BE_SOMEWHERE): "until" = it held up to the event, "since" = it holds
    /// from the event on. Written only when the event is plainly said to have happened. Null: part of the event itself.
    /// </summary>
    public string? Time { get; set; }
}

public class PrimeScriptLibrary
{
    public List<PrimeScript> Scripts { get; set; } = new();
    public List<PrimeMolecule> Molecules { get; set; } = new();
}

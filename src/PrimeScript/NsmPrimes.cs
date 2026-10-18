namespace PrimeForge;

public record NsmPrime(string Id, string Exponents, string Category);

/// <summary>
/// The 65 semantic primes of Natural Semantic Metalanguage (Goddard &amp; Wierzbicka), grouped as in the standard chart.
/// Every prime must be implemented by at least one Prime Script (enforced by tests).
/// </summary>
public static class NsmPrimes
{
    public static readonly IReadOnlyList<NsmPrime> All = new List<NsmPrime>
    {
        new("I", "I, me", "Substantives"),
        new("YOU", "you", "Substantives"),
        new("SOMEONE", "someone, person", "Substantives"),
        new("SOMETHING", "something, thing", "Substantives"),
        new("PEOPLE", "people", "Substantives"),
        new("BODY", "body", "Substantives"),

        new("KIND", "kind", "Relational substantives"),
        new("PART", "part", "Relational substantives"),

        new("THIS", "this", "Determiners"),
        new("THE_SAME", "the same", "Determiners"),
        new("OTHER", "other, else, another", "Determiners"),

        new("ONE", "one", "Quantifiers"),
        new("TWO", "two", "Quantifiers"),
        new("SOME", "some", "Quantifiers"),
        new("ALL", "all", "Quantifiers"),
        new("MUCH_MANY", "much, many", "Quantifiers"),
        new("LITTLE_FEW", "little, few", "Quantifiers"),

        new("GOOD", "good", "Evaluators"),
        new("BAD", "bad", "Evaluators"),

        new("BIG", "big", "Descriptors"),
        new("SMALL", "small", "Descriptors"),

        new("THINK", "think", "Mental predicates"),
        new("KNOW", "know", "Mental predicates"),
        new("WANT", "want", "Mental predicates"),
        new("DONT_WANT", "don't want", "Mental predicates"),
        new("FEEL", "feel", "Mental predicates"),
        new("SEE", "see", "Mental predicates"),
        new("HEAR", "hear", "Mental predicates"),

        new("SAY", "say", "Speech"),
        new("WORDS", "words", "Speech"),
        new("TRUE", "true", "Speech"),

        new("DO", "do", "Actions, events, movement"),
        new("HAPPEN", "happen", "Actions, events, movement"),
        new("MOVE", "move", "Actions, events, movement"),

        new("BE_SOMEWHERE", "be (somewhere)", "Location, existence, specification"),
        new("THERE_IS", "there is", "Location, existence, specification"),
        new("BE_SOMEONE_SOMETHING", "be (someone/something)", "Location, existence, specification"),

        new("MINE", "(is) mine, have", "Possession"),

        new("LIVE", "live", "Life and death"),
        new("DIE", "die", "Life and death"),

        new("WHEN_TIME", "when, time", "Time"),
        new("NOW", "now", "Time"),
        new("BEFORE", "before", "Time"),
        new("AFTER", "after", "Time"),
        new("A_LONG_TIME", "a long time", "Time"),
        new("A_SHORT_TIME", "a short time", "Time"),
        new("FOR_SOME_TIME", "for some time", "Time"),
        new("MOMENT", "moment", "Time"),

        new("WHERE_PLACE", "where, place", "Space"),
        new("HERE", "here", "Space"),
        new("ABOVE", "above", "Space"),
        new("BELOW", "below", "Space"),
        new("FAR", "far", "Space"),
        new("NEAR", "near", "Space"),
        new("SIDE", "side", "Space"),
        new("INSIDE", "inside", "Space"),
        new("TOUCH", "touch", "Space"),

        new("NOT", "not", "Logical concepts"),
        new("MAYBE", "maybe", "Logical concepts"),
        new("CAN", "can", "Logical concepts"),
        new("BECAUSE", "because", "Logical concepts"),
        new("IF", "if", "Logical concepts"),

        new("VERY", "very", "Augmentor, intensifier"),
        new("MORE", "more", "Augmentor, intensifier"),

        new("LIKE_AS_WAY", "like, as, way", "Similarity")
    };

    public static readonly IReadOnlySet<string> Ids = All.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
}

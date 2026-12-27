using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace PrimeForge;

/// <summary>
/// A publisher PrimeForge can learn from. It is the unit of independence: every document from one source counts as one
/// witness, so reading twenty Simple English Wikipedia articles that all say "birds have feathers" strengthens the fact
/// twenty times (Strength) but adds one witness (Confidence). A second, independent publisher saying it is what raises
/// confidence.
/// </summary>
public class KnowledgeSource
{
    /// <summary>Stable id, written on every fact the source supports (e.g. simple-wikipedia).</summary>
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>reference, textbook, facts, government, dictionary or other.</summary>
    public string Kind { get; set; } = "other";
    public string? Url { get; set; }
    public string? License { get; set; }

    /// <summary>Who writes and checks it: editors, peer review, a government agency.</summary>
    public string? Vetting { get; set; }

    /// <summary>0..1: how far a fact it states is trusted on its own.</summary>
    public double Reliability { get; set; } = 0.8;

    /// <summary>
    /// Another source this one copies from (GenericsKB quotes Simple English Wikipedia). Its facts are written under
    /// that source's id, so the copy is never counted as a second witness.
    /// </summary>
    public string? SameOriginAs { get; set; }

    /// <summary>How PrimeForge can fetch an article by title ("simple-wikipedia"), or null when text is pasted.</summary>
    public string? Fetcher { get; set; }
    public string? Notes { get; set; }

    /// <summary>Built in (shipped with PrimeForge) or added by a person.</summary>
    public bool BuiltIn { get; set; }

    /// <summary>The id facts are written under: the origin's, for a source that copies another.</summary>
    public string WitnessId => SameOriginAs ?? Id;
}

/// <summary>The sources PrimeForge knows, starting with a vetted reading list (docs/learning.md explains the choices).</summary>
public class SourceCatalog
{
    private readonly ConcurrentDictionary<string, KnowledgeSource> _sources = new(StringComparer.Ordinal);

    public SourceCatalog()
    {
        foreach (var source in StarterSources()) _sources[source.Id] = source;
    }

    public IReadOnlyList<KnowledgeSource> All() => _sources.Values.OrderBy(s => s.BuiltIn ? 0 : 1).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public KnowledgeSource? Find(string id) => _sources.TryGetValue(id, out var source) ? source : null;

    /// <summary>Adds or replaces a source. Ids are lower-case words joined by dashes.</summary>
    public KnowledgeSource Save(KnowledgeSource source)
    {
        source.Id = Slug(source.Id.Length > 0 ? source.Id : source.Name);
        if (source.Id.Length == 0) throw new ArgumentException("A source needs a name.");
        if (source.Id is "lexicon" || source.Id.StartsWith("reviewer", StringComparison.Ordinal))
            throw new ArgumentException($"'{source.Id}' is reserved.");
        if (source.Reliability is < 0 or > 1) throw new ArgumentException("Reliability is between 0 and 1.");
        if (source.SameOriginAs != null && (source.SameOriginAs == source.Id || Find(source.SameOriginAs) == null))
            throw new ArgumentException($"Unknown origin '{source.SameOriginAs}'.");
        if (_sources.TryGetValue(source.Id, out var existing)) source.BuiltIn = existing.BuiltIn;
        _sources[source.Id] = source;
        return source;
    }

    public static string Slug(string text) => Regex.Replace(text.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

    /// <summary>
    /// The first reading list (docs/learning.md has the research behind it): plain, declarative, written and checked by
    /// people, and licensed for software to read. Reliability follows how the text is vetted: agencies and their
    /// scientists highest, open encyclopedias a step lower, machine-mined collections lower still. Sources that copy one
    /// another share a witness id, so a copy never counts as a second witness.
    /// </summary>
    public static IEnumerable<KnowledgeSource> StarterSources() => new[]
    {
        new KnowledgeSource
        {
            Id = "simple-wikipedia", Name = "Simple English Wikipedia", Kind = "reference", BuiltIn = true,
            Url = "https://simple.wikipedia.org", License = "CC BY-SA 4.0 (credit and link each page; share alike)", Fetcher = "simple-wikipedia",
            Reliability = 0.75,
            Vetting = "Volunteers write and edit it under verifiability rules and a Basic English style guide. Anyone can edit, so errors happen.",
            Notes = "Short active sentences and basic words: the best first reader."
        },
        new KnowledgeSource
        {
            Id = "wikijunior", Name = "Wikijunior (Wikibooks)", Kind = "reference", BuiltIn = true, SameOriginAs = "simple-wikipedia",
            Url = "https://en.wikibooks.org/wiki/Wikijunior", License = "CC BY-SA 4.0 (credit and link each page; share alike)", Fetcher = "wikijunior",
            Reliability = 0.75,
            Vetting = "Children's non-fiction books written by Wikimedia volunteers.",
            Notes = "The simplest sentences of all (\"Earth is the planet we live on.\"). Same community as Wikipedia, so it shares its witness. Titles look like \"Wikijunior:Solar System/Earth\"."
        },
        new KnowledgeSource
        {
            Id = "usgs", Name = "USGS Water Science School", Kind = "government", BuiltIn = true,
            Url = "https://www.usgs.gov/special-topics/water-science-school", License = "US public domain (credit: U.S. Geological Survey)",
            Reliability = 0.9,
            Vetting = "Written and reviewed by US Geological Survey scientists.",
            Notes = "Paste the text of a page. Third-party images are marked and excluded."
        },
        new KnowledgeSource
        {
            Id = "nasa-space-place", Name = "NASA Space Place", Kind = "government", BuiltIn = true,
            Url = "https://spaceplace.nasa.gov", License = "NASA content, generally not under copyright (credit NASA; no endorsement)",
            Reliability = 0.85,
            Vetting = "NASA science for children, produced by JPL with NASA scientists.",
            Notes = "Conversational, so PrimeForge skips more of it. Paste the text of a page."
        },
        new KnowledgeSource
        {
            Id = "medlineplus", Name = "MedlinePlus health topics (US National Library of Medicine)", Kind = "government", BuiltIn = true,
            Url = "https://medlineplus.gov", License = "Public domain for health-topic summaries only; the A.D.A.M. encyclopedia and drug pages are copyrighted",
            Reliability = 0.9,
            Vetting = "Written and reviewed by the US National Library of Medicine.",
            Notes = "Use only the public-domain health-topic summaries."
        },
        new KnowledgeSource
        {
            Id = "genericskb", Name = "GenericsKB-Best (Allen Institute for AI)", Kind = "facts", BuiltIn = true,
            Url = "https://huggingface.co/datasets/community-datasets/generics_kb", License = "CC BY 4.0", Reliability = 0.5,
            Vetting = "Not checked by people: generic sentences mined from the web, Simple Wikipedia and others, scored by a classifier.",
            Notes = "One plain fact per line (\"Dogs have four legs.\"), ideal sentences for PrimeForge. Treat it as unvetted: let other sources or a reviewer confirm what it says."
        },
        new KnowledgeSource
        {
            Id = "pasted", Name = "Pasted text (unchecked)", Kind = "other", BuiltIn = true, Reliability = 0.45,
            Vetting = "Nobody has checked it. Facts from here do not decide answers on their own until a reviewer or another source confirms them."
        }
    };
}

/// <summary>How strict the reader is about what it learns from a document.</summary>
public enum ReadingStrictness
{
    /// <summary>Short sentences with no subordinate clause: few facts, nearly all of them right.</summary>
    Strict,
    /// <summary>Medium sentences, one subordinate clause.</summary>
    Normal,
    /// <summary>Everything that produced a fact. For measuring coverage, not for learning.</summary>
    Lenient
}

/// <summary>
/// Decides whether PrimeForge understood a sentence well enough to learn from it. A reader that writes down whatever it
/// half-parsed fills memory with confident nonsense; this one learns from what it reads cleanly and lists the rest as
/// reading gaps, which are what the next Prime Scripts should cover.
/// </summary>
public static class ReadingGate
{
    public const string Question = "question";
    public const string Instruction = "instruction";
    public const string NothingToLearn = "nothing-to-learn";
    public const string TooLong = "too-long";
    public const string ComplexClauses = "complex-clauses";
    public const string UnknownVerb = "unknown-verb";
    public const string UnclearReference = "unclear-reference";
    public const string ComplexPunctuation = "complex-punctuation";
    public const string Misparsed = "misparsed";

    public static readonly IReadOnlyDictionary<string, string> Explanations = new Dictionary<string, string>
    {
        [Question] = "A question: nothing to learn.",
        [Instruction] = "An instruction or exclamation: nothing to learn.",
        [NothingToLearn] = "No Prime Script matched: PrimeForge does not yet know how to read this kind of sentence.",
        [TooLong] = "Too long to read reliably yet.",
        [ComplexClauses] = "Has a subordinate clause (when, because, which, that...) that the reader may attach to the wrong place.",
        [UnknownVerb] = "Uses a verb PrimeForge has no meaning for yet (add it to a molecule in Scripts).",
        [UnclearReference] = "Uses a pronoun it could not tie to the article's subject (\"this\", \"that\", or \"it\" meaning something else): it might pin the fact on the wrong thing.",
        [ComplexPunctuation] = "Has a colon, semicolon, quote or bracket the parser does not handle yet, or opens with a phrase set off by a comma.",
        [Misparsed] = "The reading came out wrong-shaped (a verb form or an adjective taken for a thing, a count stuck to a unit): the structure is beyond the parser yet."
    };

    private static readonly HashSet<string> Pronouns = new(StringComparer.OrdinalIgnoreCase)
    {
        "i", "you", "he", "she", "it", "we", "they", "him", "her", "us", "them", "its", "their", "his", "this", "that", "these", "those", "one"
    };

    /// <summary>Words that measure rather than name: "live up to 25 years" counts the years of a life, not years in general.</summary>
    private static readonly HashSet<string> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        "year", "month", "week", "day", "hour", "minute", "second", "century", "decade", "time", "foot", "inch", "mile", "yard", "meter", "metre",
        "centimeter", "centimetre", "cm", "mm", "km", "kilometer", "kilometre", "kg", "kilogram", "gram", "pound", "ton", "tonne", "liter", "litre",
        "degree", "percent", "per cent", "%", "c", "f", "k", "celsius", "fahrenheit", "kelvin", "°c", "°f"
    };

    /// <summary>Relations that take an adjective or a participle as their object by design.</summary>
    private static readonly HashSet<string> AdjectivalRelations = new(StringComparer.Ordinal) { "IS", "DESCRIPTOR", "BECOME", "SEEM", "FEEL", "LOOK" };

    /// <summary>A phrase before a comma at the start ("In most species, ..."): the reader attaches it unreliably.</summary>
    private static readonly Regex FrontedPhrase = new(
        @"^(In|On|At|For|With|During|After|Before|Since|Although|Though|While|When|If|Because|As|By|From|Unlike|Like|Today|Unless|Once|Until|Over|Under|Through|Throughout|Across|Among|Around|Within|Without|Despite|Instead|However|Finally|Also|Still|Later|Then|Sometimes|Usually|Often|Eventually|Today|Now|Here|There|Thus|Therefore|Moreover|Besides|Overall|Generally|Normally|Typically|Due)\b[^,]{0,60},",
        RegexOptions.Compiled);

    /// <summary>A subordinate clause standing alone as a sentence ("Though these planets are far too hot."): it hangs off the one before.</summary>
    private static readonly Regex DanglingClause = new(@"^(Although|Though|Because|While|Whereas|Unless|If|When|Since|Which|Who|Where)\b[^,]*$", RegexOptions.Compiled);

    /// <summary>Verbs that carry grammar rather than meaning.</summary>
    private static readonly HashSet<string> FunctionVerbs = new(StringComparer.OrdinalIgnoreCase) { "be", "have", "do", "can", "will", "may", "must" };

    public record Verdict(bool Understood, string? Reason = null, string? Detail = null)
    {
        public string? Explanation => Reason == null ? null : Explanations.GetValueOrDefault(Reason);
    }

    /// <summary>The facts a sentence would add: not the story scaffolding, not word meanings from the lexicon.</summary>
    public static List<TripleFact> Claims(SentenceReading sentence, bool settled = false) => (settled ? sentence.Settled : sentence.Result).Triples
        .Where(t => !t.IsStoryEdge && t.Metadata.GetValueOrDefault("lexical") != "true" && t.ResolvedSubjectId != t.ResolvedObjectId)
        // "the flippers" is an instance of flipper: bookkeeping, not something the sentence says
        .Where(t => !string.Equals(t.Subject, t.Object, StringComparison.OrdinalIgnoreCase))
        .ToList();

    /// <summary>What an article is about, as the node ids its pronouns should mean: "Penguin" → penguin; "Solar System/Earth" → earth.</summary>
    public static IReadOnlySet<string> TopicOf(string? title)
    {
        var topic = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(title)) return topic;
        var last = title.Split('/', ':').Last().Trim();
        if (last.Length == 0) return topic;
        topic.Add(SemanticNode.BuildId(last));
        var words = last.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        topic.Add(SemanticNode.BuildId(Lexicon.NounLemma(words[^1], out _)));
        topic.Add(SemanticNode.BuildId(string.Join(' ', words.Take(words.Length - 1).Append(Lexicon.NounLemma(words[^1], out _)))));
        return topic;
    }

    private static readonly HashSet<string> Demonstratives = new(StringComparer.OrdinalIgnoreCase) { "this", "that", "these", "those" };

    /// <summary>
    /// Pronouns are where a reader most often pins a fact on the wrong thing ("This is why...", "It can...": which it?).
    /// Demonstratives standing for an idea are never accepted. Strictly, "it" and "they" are accepted only when they mean
    /// the article's subject, which in an encyclopedia article they nearly always do.
    /// </summary>
    private static string? UnclearPronoun(SentenceReading sentence, ReadingStrictness strictness, IReadOnlySet<string> topic)
    {
        foreach (var pronoun in sentence.Result.Pronouns)
        {
            var word = pronoun.Word.ToLowerInvariant();
            if (Demonstratives.Contains(word) || pronoun.Resolution.Contains("unresolved")) return word;
            if (word is "i" or "me" or "my" or "you" or "your" or "we" or "us" or "our") return word;
            if (strictness != ReadingStrictness.Strict || topic.Contains(SemanticNode.BuildId(pronoun.Name)) || topic.Contains(pronoun.NodeId)) continue;
            // "Dogs lick their owners": tied to something the sentence itself named just before
            var text = sentence.Text.ToLowerInvariant();
            var at = Regex.Match(text, $@"\b{Regex.Escape(word)}\b").Index;
            if (at > 0 && Regex.IsMatch(text[..at], $@"\b{Regex.Escape(pronoun.Name.ToLowerInvariant())}(s|es)?\b")) continue;
            return $"{word} → {pronoun.Name}";
        }
        return null;
    }

    public static Verdict Assess(SentenceReading sentence, ReadingStrictness strictness, Func<string, bool> knownVerb, IReadOnlySet<string>? topic = null)
    {
        var tree = sentence.RgTree;
        if (tree.Mood == "interrogative") return new Verdict(false, Question);
        if (tree.Mood == "imperative") return new Verdict(false, Instruction);

        var claims = Claims(sentence);
        if (claims.Count == 0) return new Verdict(false, NothingToLearn);
        if (strictness == ReadingStrictness.Lenient) return new Verdict(true);

        var words = sentence.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        // "5." or "Another 30.": the pieces a bad sentence split leaves behind
        if (words < 3 || char.IsDigit(sentence.Text.TrimStart()[0])) return new Verdict(false, Misparsed, "a fragment");
        if (DanglingClause.IsMatch(sentence.Text.Trim())) return new Verdict(false, Misparsed, "a clause without its sentence");
        var maxWords = strictness == ReadingStrictness.Strict ? 16 : 26;
        if (words > maxWords) return new Verdict(false, TooLong, $"{words} words (the limit is {maxWords})");

        if (Regex.IsMatch(sentence.Text, "[:;\"“”()\\[\\]]")) return new Verdict(false, ComplexPunctuation);
        if (strictness == ReadingStrictness.Strict && FrontedPhrase.IsMatch(sentence.Text)) return new Verdict(false, ComplexPunctuation, "opening phrase");

        // The reading tree leaves out clauses no script reads ("places where the land has no food"): count the parse's too
        var subordinate = Math.Max(Clauses(tree).Count(c => c.Relation is not ("conj" or "xcomp")),
            Regex.Matches(sentence.SyntaxTree, @"\b(relcl|advcl|ccomp|acl|csubj|csubjpass|parataxis):\(").Count);
        if (subordinate > (strictness == ReadingStrictness.Strict ? 0 : 1)) return new Verdict(false, ComplexClauses, $"{subordinate} subordinate clause(s)");

        var unknown = Verbs(tree).Select(v => v.Lemma.ToLowerInvariant())
            .FirstOrDefault(lemma => lemma.Length > 0 && !FunctionVerbs.Contains(lemma) && !knownVerb(lemma));
        if (unknown != null) return new Verdict(false, UnknownVerb, unknown);

        var unresolved = claims.SelectMany(c => new[] { c.Subject, c.Object }).FirstOrDefault(Pronouns.Contains)
            ?? UnclearPronoun(sentence, strictness, topic ?? new HashSet<string>());
        if (unresolved != null) return new Verdict(false, UnclearReference, unresolved);
        // "these planets", "this layer": which ones was said in another sentence
        if (strictness == ReadingStrictness.Strict && Nouns(tree).FirstOrDefault(n => n.Demonstrative && !n.IsPronoun) is { } pointed)
            return new Verdict(false, UnclearReference, $"{pointed.Determiner} {pointed.Text}".Trim());

        var misparsed = claims.Select(MisparsedPart).FirstOrDefault(m => m != null);
        if (misparsed != null) return new Verdict(false, Misparsed, misparsed);

        return new Verdict(true);
    }

    /// <summary>What makes a claim's shape wrong, or null: "Penguins have webbed feet used for..." read as HAS: {penguin, used}.</summary>
    private static string? MisparsedPart(TripleFact claim)
    {
        var core = RelationType.Parse(claim.Type).Core;
        if (core == "QUANTITY" && Units.Contains(claim.Subject)) return $"{claim} (a count on a unit)";
        // "between 1969 and 1972": years and other bare numbers are never things that do or have something
        if (claim.Subject.Length > 0 && claim.Subject.All(char.IsDigit)) return $"{claim} (a number read as a thing)";
        foreach (var end in new[] { claim.Subject, claim.Object })
        {
            if (end.StartsWith("story:", StringComparison.Ordinal) || end.Contains(' ')) continue;
            var word = end.ToLowerInvariant();
            if (Lexicon.VerbForm(word) is { Tag: "VBN" or "VBD" or "VBG" } form && form.Lemma != word && !Lexicon.IsAdjective(word))
                return $"{claim} (\"{end}\" is a verb form)";
            // Participles of verbs the lexicon does not list ("escaped", "inherited", "debated")
            if (word.Length > 5 && word.EndsWith("ed", StringComparison.Ordinal) && !Lexicon.Adjectives.Contains(word) && !char.IsUpper(end[0])
                && !word.EndsWith("bed", StringComparison.Ordinal) && !word.EndsWith("eed", StringComparison.Ordinal) && word != "hundred")
                return $"{claim} (\"{end}\" looks like a verb form)";
            if (!AdjectivalRelations.Contains(core) && end == claim.Object && Lexicon.Adjectives.Contains(word) && Lexicon.VerbForm(word) == null)
                return $"{claim} (\"{end}\" is an adjective)";
        }
        return null;
    }

    private static IEnumerable<RgClause> Clauses(RgTreeDto tree) => tree.Clauses.SelectMany(c => Clauses(c.Tree).Prepend(c));

    private static IEnumerable<RgVerb> Verbs(RgTreeDto tree) => tree.Verbs.Concat(tree.Clauses.SelectMany(c => Verbs(c.Tree)));

    /// <summary>Every noun in the sentence: arguments, possessors, prepositional objects, in every clause.</summary>
    private static IEnumerable<RgNoun> Nouns(RgTreeDto tree)
    {
        static IEnumerable<RgNoun> Within(RgNoun noun) => new[] { noun }
            .Concat(noun.Possessor is { } possessor ? Within(possessor) : Enumerable.Empty<RgNoun>())
            .Concat(noun.Prepositions.Where(p => p.Object != null).SelectMany(p => Within(p.Object!)));
        return tree.Subjects.Concat(tree.DirectObjects).Concat(tree.IndirectObjects).Concat(tree.Complements)
            .Concat(tree.Prepositions.Where(p => p.Object != null).Select(p => p.Object!))
            .SelectMany(Within)
            .Concat(tree.Clauses.SelectMany(c => Nouns(c.Tree)));
    }
}

/// <summary>Turns an article into prose the reader can take a sentence at a time.</summary>
public static class DocumentText
{
    /// <summary>Sections after which an encyclopedia article stops being prose.</summary>
    private static readonly HashSet<string> EndSections = new(StringComparer.OrdinalIgnoreCase)
    {
        "References", "Related pages", "Other websites", "Notes", "Sources", "Further reading", "External links", "Gallery", "See also", "Bibliography"
    };

    private static readonly (string, string)[] Abbreviations =
    {
        ("U.S.A.", "USA"), ("U.S.", "US"), ("U.K.", "UK"), ("e.g.", "for example"), ("i.e.", "that is"), ("etc.", "and so on"),
        ("Dr.", "Doctor"), ("Mr.", "Mister"), ("Mrs.", "Missus"), ("St.", "Saint"), ("approx.", "about"), ("vs.", "versus"), ("Mt.", "Mount")
    };

    public static string Prepare(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = Regex.Replace(raw, @"\[[^\]]{0,20}\]", "").Trim();   // [1], [citation needed]
            if (line.Length == 0) continue;
            // "== References ==" in wikitext-style extracts, "References" in plain ones
            if (EndSections.Contains(line.Trim('=', ' ').TrimEnd(':'))) break;
            if (line.StartsWith('=') && line.EndsWith('=')) continue;
            // A heading: short, no closing punctuation
            if (!Regex.IsMatch(line, "[.!?]\"?$") && line.Split(' ').Length <= 8) continue;
            lines.Add(line);
        }
        var prose = string.Join("\n", lines);
        prose = Regex.Replace(prose, @"\s*\([^()]{0,120}\)", "");      // (Felis catus), (meat eating)
        prose = Regex.Replace(prose, @"(\d)\s?%", "$1 percent");
        // Abbreviations would end a sentence early ("the U.S. Navy")
        foreach (var (abbreviation, word) in Abbreviations) prose = prose.Replace(abbreviation, word);
        prose = Regex.Replace(prose, @"[ \t]+", " ");
        prose = Regex.Replace(prose, @" ([.,;:!?])", "$1");
        return prose.Trim();
    }
}

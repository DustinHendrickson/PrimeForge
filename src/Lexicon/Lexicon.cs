namespace PrimeForge;

public enum WordClass
{
    Unknown,
    Noun,
    ProperNoun,
    Pronoun,
    Verb,
    Auxiliary,
    Modal,
    Adjective,
    Adverb,
    Determiner,
    Number,
    Preposition,
    Subordinator,
    Coordinator,
    Negation,
    InfinitiveTo,
    WhWord,
    Existential,
    Possessive,
    Punctuation
}

public class PronounInfo
{
    public string Lemma { get; set; } = string.Empty;
    public int Person { get; set; }
    public string Number { get; set; } = "singular";
    /// <summary>subject, object, possessive (my), possessivePronoun (mine), reflexive.</summary>
    public string Case { get; set; } = "subject";
    /// <summary>speaker / addressee for I and YOU; null otherwise.</summary>
    public string? Deixis { get; set; }
    /// <summary>Indefinite pronouns map to a substantive prime concept (someone, something, people).</summary>
    public string? PrimeConcept { get; set; }
    /// <summary>Quantifier carried by the pronoun (everyone = ALL, nobody = NOT).</summary>
    public string? Quantifier { get; set; }

    /// <summary>Grammatical gender of third-person singular pronouns: masculine (he), feminine (she), neuter (it).</summary>
    public string? Gender { get; set; }
    public bool Negative { get; set; }
}

public class DeterminerInfo
{
    public bool Definite { get; set; }
    public bool Demonstrative { get; set; }
    public string? Quantifier { get; set; }
    public bool Negative { get; set; }
}

/// <summary>
/// Deterministic English lexicon: closed-class words, irregular forms, lemmatization, verb-to-prime routing
/// and noun classes. Everything the parser knows about words lives here so coverage can grow in one place.
/// </summary>
public static class Lexicon
{
    // ---------------- Pronouns ----------------
    public static readonly Dictionary<string, PronounInfo> Pronouns = BuildPronouns();

    private static Dictionary<string, PronounInfo> BuildPronouns()
    {
        var p = new Dictionary<string, PronounInfo>(StringComparer.OrdinalIgnoreCase);
        void Add(string word, string lemma, int person, string number, string @case, string? deixis = null,
            string? primeConcept = null, string? quantifier = null, bool negative = false) =>
            p[word] = new PronounInfo
            {
                Lemma = lemma, Person = person, Number = number, Case = @case, Deixis = deixis,
                PrimeConcept = primeConcept, Quantifier = quantifier, Negative = negative,
                Gender = lemma switch { "he" => "masculine", "she" => "feminine", "it" => "neuter", _ => null }
            };

        Add("i", "I", 1, "singular", "subject", "speaker");
        Add("me", "I", 1, "singular", "object", "speaker");
        Add("my", "I", 1, "singular", "possessive", "speaker");
        Add("mine", "I", 1, "singular", "possessivePronoun", "speaker");
        Add("myself", "I", 1, "singular", "reflexive", "speaker");
        Add("we", "we", 1, "plural", "subject", "speaker");
        Add("us", "we", 1, "plural", "object", "speaker");
        Add("our", "we", 1, "plural", "possessive", "speaker");
        Add("ours", "we", 1, "plural", "possessivePronoun", "speaker");
        Add("you", "you", 2, "singular", "subject", "addressee");
        Add("your", "you", 2, "singular", "possessive", "addressee");
        Add("yours", "you", 2, "singular", "possessivePronoun", "addressee");
        Add("yourself", "you", 2, "singular", "reflexive", "addressee");
        Add("he", "he", 3, "singular", "subject");
        Add("him", "he", 3, "singular", "object");
        Add("his", "he", 3, "singular", "possessive");
        Add("himself", "he", 3, "singular", "reflexive");
        Add("she", "she", 3, "singular", "subject");
        Add("her", "she", 3, "singular", "object");
        Add("hers", "she", 3, "singular", "possessivePronoun");
        Add("herself", "she", 3, "singular", "reflexive");
        Add("it", "it", 3, "singular", "subject");
        Add("its", "it", 3, "singular", "possessive");
        Add("itself", "it", 3, "singular", "reflexive");
        Add("they", "they", 3, "plural", "subject");
        Add("them", "they", 3, "plural", "object");
        Add("their", "they", 3, "plural", "possessive");
        Add("theirs", "they", 3, "plural", "possessivePronoun");
        Add("themselves", "they", 3, "plural", "reflexive");

        Add("someone", "someone", 3, "singular", "subject", primeConcept: "someone");
        Add("somebody", "someone", 3, "singular", "subject", primeConcept: "someone");
        Add("anyone", "someone", 3, "singular", "subject", primeConcept: "someone");
        Add("anybody", "someone", 3, "singular", "subject", primeConcept: "someone");
        Add("everyone", "someone", 3, "plural", "subject", primeConcept: "someone", quantifier: "ALL");
        Add("everybody", "someone", 3, "plural", "subject", primeConcept: "someone", quantifier: "ALL");
        Add("nobody", "someone", 3, "singular", "subject", primeConcept: "someone", negative: true);
        Add("something", "something", 3, "singular", "subject", primeConcept: "something");
        Add("anything", "something", 3, "singular", "subject", primeConcept: "something");
        Add("everything", "something", 3, "plural", "subject", primeConcept: "something", quantifier: "ALL");
        Add("nothing", "something", 3, "singular", "subject", primeConcept: "something", negative: true);
        Add("somewhere", "somewhere", 3, "singular", "subject", primeConcept: "place");
        Add("everywhere", "somewhere", 3, "singular", "subject", primeConcept: "place", quantifier: "ALL");
        Add("nowhere", "somewhere", 3, "singular", "subject", primeConcept: "place", negative: true);
        Add("this", "this", 3, "singular", "subject");
        Add("that", "that", 3, "singular", "subject");
        Add("these", "this", 3, "plural", "subject");
        Add("those", "that", 3, "plural", "subject");
        return p;
    }

    // ---------------- Determiners and quantifiers ----------------
    public static readonly Dictionary<string, DeterminerInfo> Determiners = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a"] = new() { },
        ["an"] = new() { },
        ["the"] = new() { Definite = true },
        ["this"] = new() { Definite = true, Demonstrative = true, Quantifier = "THIS" },
        ["that"] = new() { Definite = true, Demonstrative = true, Quantifier = "THIS" },
        ["these"] = new() { Definite = true, Demonstrative = true, Quantifier = "THIS" },
        ["those"] = new() { Definite = true, Demonstrative = true, Quantifier = "THIS" },
        ["some"] = new() { Quantifier = "SOME" },
        ["any"] = new() { Quantifier = "SOME" },
        ["all"] = new() { Quantifier = "ALL" },
        ["every"] = new() { Quantifier = "ALL" },
        ["each"] = new() { Quantifier = "ALL" },
        ["many"] = new() { Quantifier = "MANY" },
        ["much"] = new() { Quantifier = "MUCH" },
        ["few"] = new() { Quantifier = "FEW" },
        ["several"] = new() { Quantifier = "SOME" },
        ["no"] = new() { Negative = true },
        ["other"] = new() { Quantifier = "OTHER" },
        ["another"] = new() { Quantifier = "OTHER" },
        ["same"] = new() { Definite = true, Quantifier = "THE_SAME" },
        ["more"] = new() { Quantifier = "MORE" },
        ["most"] = new() { Quantifier = "MANY" },
        ["less"] = new() { Quantifier = "LITTLE" },
    };

    public static readonly Dictionary<string, int> Numbers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7,
        ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["twenty"] = 20,
        ["hundred"] = 100, ["thousand"] = 1000
    };

    // ---------------- Function words ----------------
    public static readonly HashSet<string> Prepositions = Set(
        "in", "inside", "within", "into", "on", "onto", "upon", "at", "under", "below", "beneath", "underneath",
        "above", "over", "near", "beside", "by", "next", "far", "of", "to", "from", "with", "without", "for", "about",
        "through", "across", "along", "around", "behind", "between", "among", "against", "toward", "towards",
        "during", "until", "till", "since", "like", "as", "than", "off", "out", "up", "down", "outside", "past");

    /// <summary>Multi-word prepositions, longest first; joined with '_' into a single token by the tokenizer.</summary>
    public static readonly string[][] MultiWordPrepositions =
    {
        // Not a preposition, but one word in all but spelling: a negation that also says it was so before
        new[] { "no", "longer" },
        new[] { "in", "front", "of" }, new[] { "on", "top", "of" }, new[] { "on", "the", "side", "of" },
        new[] { "next", "to" }, new[] { "close", "to" }, new[] { "far", "from" }, new[] { "far", "away", "from" },
        new[] { "because", "of" }, new[] { "out", "of" }, new[] { "inside", "of" }, new[] { "instead", "of" },
        new[] { "the", "same", "as" }
    };

    public static readonly HashSet<string> Subordinators = Set(
        "if", "unless", "because", "since", "when", "whenever", "while", "before", "after", "until", "although",
        "though", "so", "once");

    public static readonly HashSet<string> Coordinators = Set("and", "or", "but");

    public static readonly HashSet<string> WhWords = Set("who", "whom", "whose", "what", "which", "where", "when", "why", "how");

    public static readonly Dictionary<string, string> BeForms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["be"] = "VB", ["am"] = "VBP", ["are"] = "VBP", ["is"] = "VBZ", ["was"] = "VBD", ["were"] = "VBD",
        ["been"] = "VBN", ["being"] = "VBG", ["'m"] = "VBP", ["'re"] = "VBP"
    };

    public static readonly Dictionary<string, string> HaveForms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["have"] = "VBP", ["has"] = "VBZ", ["had"] = "VBD", ["having"] = "VBG", ["'ve"] = "VBP"
    };

    public static readonly Dictionary<string, string> DoForms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["do"] = "VBP", ["does"] = "VBZ", ["did"] = "VBD", ["done"] = "VBN", ["doing"] = "VBG"
    };

    /// <summary>Modal → the prime-level operator it expresses (null = tense only).</summary>
    public static readonly Dictionary<string, string?> Modals = new(StringComparer.OrdinalIgnoreCase)
    {
        ["can"] = "CAN", ["could"] = "CAN", ["may"] = "MAYBE", ["might"] = "MAYBE", ["must"] = null,
        ["shall"] = null, ["should"] = null, ["will"] = null, ["would"] = null, ["'ll"] = null, ["'d"] = null
    };

    public static readonly HashSet<string> NegationWords = Set("not", "n't", "never", "no_longer");

    // ---------------- Adverbs ----------------
    public static readonly HashSet<string> Intensifiers = Set("very", "really", "extremely", "so", "too", "quite", "more", "most", "less");

    /// <summary>Time adverbs → canonical time node.</summary>
    public static readonly Dictionary<string, string> TimeAdverbs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["now"] = "now", ["today"] = "today", ["yesterday"] = "yesterday", ["tomorrow"] = "tomorrow",
        ["then"] = "then", ["soon"] = "soon", ["later"] = "later", ["before"] = "before", ["afterwards"] = "after",
        ["already"] = "already", ["tonight"] = "tonight", ["recently"] = "recently", ["always"] = "always",
        ["often"] = "often", ["sometimes"] = "sometimes", ["once"] = "once", ["again"] = "again", ["ago"] = "ago"
    };

    public static readonly Dictionary<string, string> PlaceAdverbs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["here"] = "here", ["there"] = "there", ["away"] = "away", ["home"] = "home", ["outside"] = "outside",
        ["inside"] = "inside", ["up"] = "up", ["down"] = "down", ["above"] = "above", ["below"] = "below",
        ["nearby"] = "near", ["far"] = "far"
    };

    public static readonly HashSet<string> ModalAdverbs = Set("maybe", "perhaps", "probably", "possibly");

    public static readonly HashSet<string> OtherAdverbs = Set(
        "also", "anymore", "too", "still", "just", "only", "even", "well", "fast", "hard", "together", "almost", "quickly",
        "slowly", "very", "really", "extremely", "quite", "so", "more", "most", "less", "much", "badly", "right");

    // ---------------- Adjectives ----------------
    public static readonly HashSet<string> Adjectives = Set(
        "good", "bad", "big", "small", "large", "little", "huge", "tiny", "great", "terrible", "awful", "excellent",
        "nice", "fine", "wonderful", "horrible", "tall", "short", "long", "old", "young", "new", "happy", "sad",
        "angry", "afraid", "scared", "glad", "tired", "hungry", "thirsty", "sick", "ill", "well", "red", "brown",
        "black", "white", "blue", "green", "yellow", "orange", "purple", "pink", "gray", "grey", "golden", "hot",
        "cold", "warm", "cool", "wet", "dry", "true", "false", "real", "alive", "dead", "same", "different",
        "fast", "slow", "quick", "heavy", "light", "strong", "weak", "soft", "hard", "smooth", "rough", "loud",
        "quiet", "bright", "dark", "clean", "dirty", "full", "empty", "rich", "poor", "kind", "mean", "smart",
        "clever", "stupid", "beautiful", "ugly", "pretty", "friendly", "important", "easy", "difficult", "hard",
        "high", "low", "deep", "wide", "narrow", "thick", "thin", "fat", "far", "near", "close", "open", "closed",
        "sweet", "sour", "bitter", "free", "busy", "ready", "sure", "right", "wrong", "possible", "impossible",
        "funny", "serious", "brave", "calm", "gentle", "wild", "safe", "dangerous", "lonely", "proud", "curious",
        "lazy", "sleepy", "crazy", "noisy", "shy", "silly", "tiny", "giant", "enormous", "evil", "nervous", "excited",
        "bored", "worried", "surprised", "able", "unable", "likely", "unlikely", "wealthy", "healthy", "obvious", "sorry");

    private static readonly string[] AdjectiveSuffixes = { "ful", "ous", "ive", "able", "ible", "less", "ish", "ic", "ical", "al", "ary" };

    /// <summary>Synonyms that express an evaluator/descriptor prime, with an optional intensity wrapper.</summary>
    public static readonly Dictionary<string, (string Prime, string? Intensity)> AdjectivePrimes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["good"] = ("good", null), ["nice"] = ("good", null), ["fine"] = ("good", null), ["great"] = ("good", "VERY"),
        ["excellent"] = ("good", "VERY"), ["wonderful"] = ("good", "VERY"), ["kind"] = ("good", null),
        ["bad"] = ("bad", null), ["terrible"] = ("bad", "VERY"), ["awful"] = ("bad", "VERY"),
        ["horrible"] = ("bad", "VERY"), ["evil"] = ("bad", "VERY"), ["wrong"] = ("bad", null),
        ["big"] = ("big", null), ["large"] = ("big", null), ["tall"] = ("big", null), ["huge"] = ("big", "VERY"),
        ["giant"] = ("big", "VERY"), ["enormous"] = ("big", "VERY"),
        ["small"] = ("small", null), ["little"] = ("small", null), ["short"] = ("small", null),
        ["tiny"] = ("small", "VERY"),
        ["true"] = ("true", null), ["real"] = ("true", null), ["false"] = ("true", "NOT"),
        ["alive"] = ("live", null), ["dead"] = ("die", null),
        ["same"] = ("the same", null), ["different"] = ("other", null),
        ["near"] = ("near", null), ["close"] = ("near", null), ["far"] = ("far", null)
    };

    /// <summary>
    /// Dimensions that descriptive adjectives give a value of: brown is a color, huge a size. Lexical Prime Scripts write
    /// KIND: {brown, color}, so "What color is Rex?" and "How big is Rex?" can be answered from the graph. A word may
    /// belong to more than one (short: height and length); the first listed is the one "how short" asks about.
    /// </summary>
    public static readonly Dictionary<string, HashSet<string>> AdjectiveClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["color"] = Set("red", "brown", "black", "white", "blue", "green", "yellow", "orange", "purple", "pink", "gray",
            "grey", "golden"),
        ["size"] = Set("big", "small", "large", "little", "huge", "tiny", "giant", "enormous"),
        ["age"] = Set("old", "young", "new"),
        ["height"] = Set("tall", "short", "high", "low"),
        ["length"] = Set("long", "short"),
        ["weight"] = Set("heavy", "light"),
        ["speed"] = Set("fast", "slow", "quick"),
        ["temperature"] = Set("hot", "cold", "warm", "cool")
    };

    /// <summary>Nouns that name a dimension ("What color is…", "What size is…") → the dimension.</summary>
    public static readonly Dictionary<string, string> DimensionNouns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["color"] = "color", ["colour"] = "color", ["size"] = "size", ["age"] = "age", ["height"] = "height",
        ["length"] = "length", ["weight"] = "weight", ["speed"] = "speed", ["temperature"] = "temperature"
    };

    /// <summary>Irregular comparatives → base adjective.</summary>
    public static readonly Dictionary<string, string> IrregularComparatives = new(StringComparer.OrdinalIgnoreCase)
    {
        ["better"] = "good", ["best"] = "good", ["worse"] = "bad", ["worst"] = "bad", ["more"] = "much",
        ["less"] = "little", ["further"] = "far", ["farther"] = "far", ["bigger"] = "big", ["biggest"] = "big"
    };

    // ---------------- Verbs ----------------
    /// <summary>lemma → (past, pastParticiple).</summary>
    public static readonly Dictionary<string, (string Past, string Participle)> IrregularVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["be"] = ("was", "been"), ["have"] = ("had", "had"), ["do"] = ("did", "done"), ["go"] = ("went", "gone"),
        ["come"] = ("came", "come"), ["see"] = ("saw", "seen"), ["hear"] = ("heard", "heard"), ["say"] = ("said", "said"),
        ["think"] = ("thought", "thought"), ["know"] = ("knew", "known"), ["feel"] = ("felt", "felt"),
        ["make"] = ("made", "made"), ["take"] = ("took", "taken"), ["give"] = ("gave", "given"), ["eat"] = ("ate", "eaten"),
        ["drink"] = ("drank", "drunk"), ["run"] = ("ran", "run"), ["swim"] = ("swam", "swum"), ["get"] = ("got", "gotten"),
        ["find"] = ("found", "found"), ["lend"] = ("lent", "lent"), ["tell"] = ("told", "told"), ["speak"] = ("spoke", "spoken"),
        ["write"] = ("wrote", "written"), ["read"] = ("read", "read"), ["sit"] = ("sat", "sat"), ["stand"] = ("stood", "stood"),
        ["lie"] = ("lay", "lain"), ["lay"] = ("laid", "laid"), ["fall"] = ("fell", "fallen"), ["hold"] = ("held", "held"), ["bring"] = ("brought", "brought"),
        ["buy"] = ("bought", "bought"), ["catch"] = ("caught", "caught"), ["teach"] = ("taught", "taught"),
        ["leave"] = ("left", "left"), ["lose"] = ("lost", "lost"), ["meet"] = ("met", "met"), ["pay"] = ("paid", "paid"),
        ["put"] = ("put", "put"), ["sleep"] = ("slept", "slept"), ["win"] = ("won", "won"), ["cut"] = ("cut", "cut"),
        ["hit"] = ("hit", "hit"), ["let"] = ("let", "let"), ["set"] = ("set", "set"), ["become"] = ("became", "become"),
        ["begin"] = ("began", "begun"), ["break"] = ("broke", "broken"), ["choose"] = ("chose", "chosen"),
        ["drive"] = ("drove", "driven"), ["fly"] = ("flew", "flown"), ["forget"] = ("forgot", "forgotten"),
        ["grow"] = ("grew", "grown"), ["hide"] = ("hid", "hidden"), ["ride"] = ("rode", "ridden"), ["rise"] = ("rose", "risen"),
        ["sing"] = ("sang", "sung"), ["steal"] = ("stole", "stolen"), ["throw"] = ("threw", "thrown"), ["wear"] = ("wore", "worn"),
        ["bite"] = ("bit", "bitten"), ["build"] = ("built", "built"), ["send"] = ("sent", "sent"), ["spend"] = ("spent", "spent"),
        ["keep"] = ("kept", "kept"), ["sell"] = ("sold", "sold"), ["understand"] = ("understood", "understood"),
        ["mean"] = ("meant", "meant"), ["hurt"] = ("hurt", "hurt"), ["feed"] = ("fed", "fed"), ["lead"] = ("led", "led"),
        ["shoot"] = ("shot", "shot"), ["shake"] = ("shook", "shaken"), ["wake"] = ("woke", "woken"), ["hang"] = ("hung", "hung"),
        ["dig"] = ("dug", "dug"), ["draw"] = ("drew", "drawn"), ["blow"] = ("blew", "blown"), ["show"] = ("showed", "shown"),
        ["fight"] = ("fought", "fought"), ["seek"] = ("sought", "sought"), ["sink"] = ("sank", "sunk"), ["ring"] = ("rang", "rung"),
        ["bear"] = ("bore", "born"), ["forgive"] = ("forgave", "forgiven"), ["freeze"] = ("froze", "frozen"),
        ["light"] = ("lit", "lit"), ["slide"] = ("slid", "slid"), ["spin"] = ("spun", "spun"), ["tear"] = ("tore", "torn")
    };

    public static readonly HashSet<string> RegularVerbs = Set(
        "walk", "talk", "want", "like", "love", "hate", "need", "help", "play", "work", "look", "watch", "listen",
        "touch", "move", "place", "happen", "live", "die", "call", "ask", "answer", "open", "close", "start", "stop", "try",
        "use", "kill", "jump", "climb", "cook", "clean", "wash", "carry", "push", "pull", "pick", "kick", "bark",
        "smile", "laugh", "cry", "wait", "stay", "visit", "learn", "remember", "believe", "hope", "wish", "agree",
        "enjoy", "prefer", "own", "possess", "contain", "belong", "seem", "appear", "exist", "occur", "cause",
        "create", "change", "turn", "return", "arrive", "travel", "enter", "notice", "decide", "plan", "attack",
        "chase", "follow", "lift", "drop", "fill", "cover", "kiss", "hug", "dance", "rain", "snow", "paint",
        "point", "fix", "finish", "add", "miss", "share", "save", "serve", "smell", "taste", "sound", "rest",
        "breathe", "imagine", "guess", "suppose", "realize", "recognize", "consider", "wonder", "doubt",
        "desire", "fear", "worry", "care", "mention", "explain", "describe", "reply", "shout", "whisper",
        "yell", "observe", "stare", "glance", "crawl", "roll", "slip", "hop", "march", "wander", "hurry",
        "rush", "approach", "depart", "pass", "reach", "land", "fly", "swim", "clap", "tap", "press", "rub",
        "scratch", "lick", "chew", "swallow", "sip", "taste", "slice", "chop", "carve", "separate", "join",
        "mix", "pour", "spill", "drown", "survive", "kill", "murder", "grow", "plant", "shine", "glow", "burn",
        "melt", "boil", "bake", "fry", "dress", "brush", "comb", "bathe", "shower", "dream", "pray", "thank",
        "greet", "invite", "order", "obey", "allow", "refuse", "accept", "receive", "deliver", "offer", "lend",
        "borrow", "steal", "rob", "own", "hire", "fire", "marry", "divorce", "raise", "lower", "count", "measure",
        "weigh", "compare", "prove", "test", "check", "search", "discover", "invent", "design", "produce", "trust",
        "manage", "fail", "decline", "neglect", "attempt", "continue", "promise", "pretend", "assume", "suspect", "expect",
        "claim", "insist", "announce", "admit", "deny", "suggest", "argue", "purchase", "donate", "inherit", "acquire");

    /// <summary>Verb lemma → the semantic prime it expresses. Unlisted verbs default to DO.</summary>
    public static readonly Dictionary<string, string> VerbPrimes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["be"] = "BE", ["have"] = "HAVE", ["own"] = "HAVE", ["possess"] = "HAVE", ["belong"] = "HAVE",
        ["think"] = "THINK", ["believe"] = "THINK", ["suppose"] = "THINK", ["guess"] = "THINK", ["imagine"] = "THINK",
        ["consider"] = "THINK", ["wonder"] = "THINK", ["doubt"] = "THINK", ["dream"] = "THINK",
        ["assume"] = "THINK", ["suspect"] = "THINK", ["expect"] = "THINK", ["pretend"] = "THINK",
        ["know"] = "KNOW", ["understand"] = "KNOW", ["realize"] = "KNOW", ["remember"] = "KNOW", ["learn"] = "KNOW",
        ["recognize"] = "KNOW", ["discover"] = "KNOW", ["forget"] = "KNOW",
        ["want"] = "WANT", ["wish"] = "WANT", ["desire"] = "WANT", ["need"] = "WANT", ["hope"] = "WANT",
        ["like"] = "FEEL", ["love"] = "FEEL", ["hate"] = "FEEL", ["enjoy"] = "FEEL", ["prefer"] = "WANT",
        ["feel"] = "FEEL", ["fear"] = "FEEL", ["worry"] = "FEEL", ["care"] = "FEEL",
        ["see"] = "SEE", ["look"] = "SEE", ["watch"] = "SEE", ["notice"] = "SEE", ["observe"] = "SEE",
        ["stare"] = "SEE", ["glance"] = "SEE",
        ["hear"] = "HEAR", ["listen"] = "HEAR",
        ["say"] = "SAY", ["tell"] = "SAY", ["speak"] = "SAY", ["talk"] = "SAY", ["ask"] = "SAY", ["answer"] = "SAY",
        ["claim"] = "SAY", ["insist"] = "SAY", ["announce"] = "SAY", ["admit"] = "SAY", ["deny"] = "SAY", ["promise"] = "SAY",
        ["suggest"] = "SAY", ["argue"] = "SAY",
        ["reply"] = "SAY", ["mention"] = "SAY", ["explain"] = "SAY", ["describe"] = "SAY", ["shout"] = "SAY",
        ["whisper"] = "SAY", ["yell"] = "SAY", ["call"] = "SAY", ["write"] = "SAY", ["read"] = "SEE",
        ["do"] = "DO", ["make"] = "DO", ["happen"] = "HAPPEN", ["occur"] = "HAPPEN",
        ["move"] = "MOVE", ["go"] = "MOVE", ["come"] = "MOVE", ["walk"] = "MOVE", ["run"] = "MOVE", ["fly"] = "MOVE",
        ["swim"] = "MOVE", ["jump"] = "MOVE", ["climb"] = "MOVE", ["crawl"] = "MOVE", ["roll"] = "MOVE",
        ["fall"] = "MOVE", ["travel"] = "MOVE", ["arrive"] = "MOVE", ["leave"] = "MOVE", ["return"] = "MOVE",
        ["enter"] = "MOVE", ["wander"] = "MOVE", ["hurry"] = "MOVE", ["rush"] = "MOVE", ["march"] = "MOVE",
        ["hop"] = "MOVE", ["approach"] = "MOVE", ["depart"] = "MOVE", ["pass"] = "MOVE", ["ride"] = "MOVE",
        ["drive"] = "MOVE", ["dance"] = "MOVE", ["rise"] = "MOVE", ["slide"] = "MOVE",
        ["touch"] = "TOUCH", ["hit"] = "TOUCH", ["kick"] = "TOUCH", ["kiss"] = "TOUCH", ["hug"] = "TOUCH",
        ["tap"] = "TOUCH", ["press"] = "TOUCH", ["rub"] = "TOUCH", ["lick"] = "TOUCH", ["scratch"] = "TOUCH",
        ["live"] = "LIVE", ["survive"] = "LIVE", ["die"] = "DIE", ["drown"] = "DIE",
        ["exist"] = "THERE_IS"
    };

    /// <summary>Objects that are done rather than handed over: "gave Rex a bath" leaves nobody having one.</summary>
    public static readonly HashSet<string> EventNouns = Set("kiss", "hug", "bath", "speech", "look", "call", "push", "kick", "smile", "answer",
        "chance", "break", "ride", "party", "try", "hand", "help", "warning", "lesson", "advice", "name", "reason", "time", "shower", "talk");

    // ---------------- Nouns ----------------
    public static readonly Dictionary<string, string> IrregularPlurals = new(StringComparer.OrdinalIgnoreCase)
    {
        ["children"] = "child", ["men"] = "man", ["women"] = "woman", ["feet"] = "foot", ["teeth"] = "tooth",
        ["mice"] = "mouse", ["geese"] = "goose", ["persons"] = "person", ["wolves"] = "wolf", ["leaves"] = "leaf",
        ["knives"] = "knife", ["lives"] = "life", ["wives"] = "wife", ["halves"] = "half", ["shelves"] = "shelf",
        ["fish"] = "fish", ["sheep"] = "sheep", ["deer"] = "deer", ["oxen"] = "ox"
    };

    /// <summary>Nouns that never take -s plural stripping.</summary>
    private static readonly HashSet<string> SingularNounsEndingInS = Set(
        "bus", "glass", "grass", "class", "gas", "boss", "dress", "kiss", "news", "lens", "bonus", "virus", "series",
        "species", "chaos", "canvas", "cactus", "iris", "process", "this", "is", "was", "has", "yes", "us", "always",
        "people", "words", "status");

    /// <summary>Noun classes used by Prime Script conditions (noun_class test).</summary>
    public static readonly Dictionary<string, HashSet<string>> NounClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["body_part"] = Set("body", "head", "face", "hair", "eye", "ear", "nose", "mouth", "tooth", "tongue", "lip",
            "neck", "shoulder", "arm", "elbow", "hand", "finger", "thumb", "nail", "chest", "back", "stomach", "belly",
            "leg", "knee", "foot", "toe", "heart", "brain", "skin", "bone", "blood", "tail", "paw", "wing", "fur",
            "claw", "beak", "horn", "feather"),
        ["person"] = Set("person", "people", "man", "woman", "boy", "girl", "child", "baby", "friend", "mother", "mom", "mum", "dad", "grandma", "grandpa",
            "father", "parent", "brother", "sister", "son", "daughter", "teacher", "doctor", "student", "king",
            "queen", "human", "someone", "family", "neighbor", "wife", "husband", "kid", "adult"),
        ["place"] = Set("place", "house", "home", "room", "kitchen", "bedroom", "city", "town", "village", "country",
            "world", "garden", "park", "street", "road", "school", "store", "shop", "forest", "field", "river",
            "lake", "sea", "ocean", "mountain", "hill", "beach", "yard", "office", "church", "hospital", "farm",
            "ground", "floor", "sky", "earth", "land", "island", "desert", "building", "library", "museum", "airport", "station", "restaurant", "hotel", "market", "theater", "bathroom", "basement", "attic", "garage", "hall", "barn", "cave", "zoo",
            "castle", "prison", "university", "college", "apartment", "state", "continent", "region", "inside", "outside", "here", "there", "somewhere"),
        ["time"] = Set("time", "moment", "second", "minute", "hour", "day", "night", "morning", "afternoon", "evening",
            "week", "month", "year", "century", "today", "yesterday", "tomorrow", "now", "while", "season", "summer",
            "winter", "spring", "autumn", "fall", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"),
        ["words"] = Set("word", "words", "name", "sentence", "language", "story", "message", "letter", "question",
            "answer", "speech", "text", "book", "song", "poem", "phrase"),
        ["kind"] = Set("kind", "type", "sort", "species", "breed", "class"),
        ["part"] = Set("part", "piece", "half", "section", "side", "top", "bottom", "end", "edge", "middle"),
        ["liquid"] = Set("water", "milk", "juice", "coffee", "tea", "wine", "beer", "soup", "oil", "blood", "rain"),
        ["food"] = Set("food", "apple", "bread", "meat", "cake", "rice", "fruit", "egg", "cheese", "banana", "fish",
            "sandwich", "pizza", "soup", "vegetable", "carrot", "bone"),
        ["animal"] = Set("animal", "dog", "cat", "bird", "fish", "horse", "cow", "pig", "sheep", "mouse", "wolf",
            "lion", "tiger", "bear", "rabbit", "snake", "duck", "chicken", "goat", "deer", "fox", "monkey", "elephant")
    };

    /// <summary>Verbs whose place phrase says where the object ends up: "put the book on the table".</summary>
    public static readonly HashSet<string> PlacementVerbs = Set("put", "place", "lay", "set", "hide", "keep", "store", "hang", "drop", "leave", "stick", "pour", "park", "load");

    /// <summary>What one can come to or arrive in without being anywhere: "came to the conclusion", "arrived in March".</summary>
    public static readonly HashSet<string> Nowhere = Set("conclusion", "decision", "agreement", "end", "point", "idea", "answer", "question", "topic", "subject", "sleep", "war",
        "work", "rescue", "power", "life", "aid", "attention", "tear", "hurry", "time", "moment", "day", "night", "morning", "afternoon", "evening", "week", "month", "year",
        "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday", "spring", "summer", "autumn", "winter");

    /// <summary>Common nouns whose endings look adjectival.</summary>
    private static readonly HashSet<string> KnownNouns = Set(
        "library", "animal", "festival", "hospital", "capital", "signal", "metal", "crystal", "terminal", "criminal", "individual",
        "native", "relative", "detective", "motive", "objective", "machine", "medal", "pedal", "rival", "arrival", "potential");

    /// <summary>
    /// Lexical gender of person nouns whose meaning carries it (sister, boy). Proper names are deliberately absent:
    /// a name says nothing about which pronoun the text will use.
    /// </summary>
    public static readonly Dictionary<string, string> NounGenders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["man"] = "masculine", ["boy"] = "masculine", ["father"] = "masculine", ["brother"] = "masculine",
        ["son"] = "masculine", ["husband"] = "masculine", ["king"] = "masculine", ["uncle"] = "masculine",
        ["nephew"] = "masculine", ["grandfather"] = "masculine", ["dad"] = "masculine", ["grandpa"] = "masculine",
        ["woman"] = "feminine", ["girl"] = "feminine", ["mother"] = "feminine", ["sister"] = "feminine",
        ["daughter"] = "feminine", ["wife"] = "feminine", ["queen"] = "feminine", ["aunt"] = "feminine",
        ["niece"] = "feminine", ["grandmother"] = "feminine", ["mom"] = "feminine", ["mum"] = "feminine", ["grandma"] = "feminine"
    };

    /// <summary>Wh-words → the prime concept they ask about.</summary>
    public static readonly Dictionary<string, string> WhConcepts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["who"] = "someone", ["whom"] = "someone", ["whose"] = "someone", ["what"] = "something",
        ["which"] = "something", ["where"] = "place", ["when"] = "time", ["why"] = "because", ["how"] = "way"
    };

    // ---------------- Lookups ----------------
    public static bool IsAdjective(string word)
    {
        var lower = word.ToLowerInvariant();
        if (Adjectives.Contains(lower)) return true;
        // Suffix guesses (-al, -ous, -ive...) never override a known noun (animal, festival) or verb
        if (lower.Length > 5 && AdjectiveSuffixes.Any(lower.EndsWith) && !RegularVerbs.Contains(lower)
            && !NounClasses.Values.Any(c => c.Contains(lower)) && !KnownNouns.Contains(lower))
            return true;
        return false;
    }

    /// <summary>Comparative / superlative adjective → (base, superlative).</summary>
    public static (string Base, bool Superlative)? Comparative(string word)
    {
        var lower = word.ToLowerInvariant();
        if (IrregularComparatives.TryGetValue(lower, out var irregular))
            return (irregular, lower is "best" or "worst" or "most" or "biggest");
        foreach (var (suffix, superlative) in new[] { ("est", true), ("er", false) })
        {
            if (!lower.EndsWith(suffix) || lower.Length <= suffix.Length + 2) continue;
            var stem = lower[..^suffix.Length];
            foreach (var candidate in new[] { stem, stem + "e", stem.EndsWith("i") ? stem[..^1] + "y" : stem,
                         stem.Length > 2 && stem[^1] == stem[^2] ? stem[..^1] : stem })
            {
                if (Adjectives.Contains(candidate)) return (candidate, superlative);
            }
        }
        return null;
    }

    public static bool IsKnownVerbLemma(string lemma) =>
        RegularVerbs.Contains(lemma) || IrregularVerbs.ContainsKey(lemma) || VerbPrimes.ContainsKey(lemma);

    /// <summary>Returns (lemma, tag) when the word is a recognisable verb form; null otherwise.</summary>
    public static (string Lemma, string Tag)? VerbForm(string word)
    {
        var lower = word.ToLowerInvariant();
        if (BeForms.TryGetValue(lower, out var beTag)) return ("be", beTag);
        if (HaveForms.TryGetValue(lower, out var haveTag)) return ("have", haveTag);
        if (DoForms.TryGetValue(lower, out var doTag)) return ("do", doTag);

        // Base form wins over identical past forms (cut, put, read, come): present tense by default
        if (IsKnownVerbLemma(lower)) return (lower, "VBP");
        foreach (var (lemma, forms) in IrregularVerbs)
        {
            if (lower == forms.Past) return (lemma, "VBD");
            if (lower == forms.Participle) return (lemma, "VBN");
        }

        if (lower.EndsWith("ing") && lower.Length > 4)
        {
            var lemma = FirstKnownVerb(StemCandidates(lower[..^3]));
            if (lemma != null) return (lemma, "VBG");
        }
        if (lower.EndsWith("ed") && lower.Length > 3)
        {
            var stem = lower[..^2];
            var lemma = FirstKnownVerb(StemCandidates(stem).Prepend(lower[..^1]).Append(stem.EndsWith("i") ? stem[..^1] + "y" : stem));
            if (lemma != null) return (lemma, "VBD");
        }
        if (lower.EndsWith("s") && lower.Length > 2)
        {
            var candidates = new List<string> { lower[..^1] };
            if (lower.EndsWith("es")) candidates.Add(lower[..^2]);
            if (lower.EndsWith("ies")) candidates.Add(lower[..^3] + "y");
            var lemma = FirstKnownVerb(candidates);
            if (lemma != null) return (lemma, "VBZ");
        }
        return null;
    }

    /// <summary>Lemmatizes an unknown word that the tagger has decided is a verb.</summary>
    public static (string Lemma, string Tag) GuessVerb(string word)
    {
        var known = VerbForm(word);
        if (known != null) return known.Value;
        var lower = word.ToLowerInvariant();
        if (lower.EndsWith("ing") && lower.Length > 4) return (StemCandidates(lower[..^3]).Last(), "VBG");
        if (lower.EndsWith("ied")) return (lower[..^3] + "y", "VBD");
        if (lower.EndsWith("ed") && lower.Length > 3) return (lower[..^2], "VBD");
        if (lower.EndsWith("ies")) return (lower[..^3] + "y", "VBZ");
        if (lower.EndsWith("es") && (lower.EndsWith("ches") || lower.EndsWith("shes") || lower.EndsWith("xes") || lower.EndsWith("sses")))
            return (lower[..^2], "VBZ");
        if (lower.EndsWith("s") && !lower.EndsWith("ss")) return (lower[..^1], "VBZ");
        return (lower, "VBP");
    }

    public static string NounLemma(string word, out bool plural)
    {
        var lower = word.ToLowerInvariant();
        plural = false;
        if (IrregularPlurals.TryGetValue(lower, out var irregular))
        {
            plural = lower != irregular || lower is "fish" or "sheep" or "deer";
            return irregular;
        }
        if (lower == "people") { plural = true; return "people"; }
        if (lower.Length <= 3 || SingularNounsEndingInS.Contains(lower) || lower.EndsWith("ss") || lower.EndsWith("us")
            || lower.EndsWith("is") || !lower.EndsWith("s"))
            return lower;

        plural = true;
        if (lower.EndsWith("ies")) return lower[..^3] + "y";
        if (lower.EndsWith("ches") || lower.EndsWith("shes") || lower.EndsWith("xes") || lower.EndsWith("sses") || lower.EndsWith("zes"))
            return lower[..^2];
        if (lower.EndsWith("oes") && lower.Length > 4) return lower[..^2];
        return lower[..^1];
    }

    public static string VerbPrime(string lemma) => VerbPrimes.TryGetValue(lemma, out var prime) ? prime : "DO";

    public static bool InNounClass(string lemma, string nounClass) =>
        NounClasses.TryGetValue(nounClass, out var members) && members.Contains(lemma);

    /// <summary>Every dimension an adjective gives a value of (brown → color; short → height, length).</summary>
    public static IEnumerable<string> AdjectiveDimensions(string adjective) =>
        AdjectiveClasses.Where(c => c.Value.Contains(adjective)).Select(c => c.Key);

    /// <summary>The dimension "how &lt;adjective&gt;" asks about: how big → size, how old → age.</summary>
    public static string? DimensionOf(string adjective) => AdjectiveDimensions(adjective).FirstOrDefault();

    private static IEnumerable<string> StemCandidates(string stem)
    {
        yield return stem;
        yield return stem + "e";
        if (stem.Length > 2 && stem[^1] == stem[^2]) yield return stem[..^1];
        if (stem.EndsWith("y")) yield return stem[..^1] + "ie";
    }

    private static string? FirstKnownVerb(IEnumerable<string> candidates) => candidates.FirstOrDefault(IsKnownVerbLemma);

    private static HashSet<string> Set(params string[] words) => new(words, StringComparer.OrdinalIgnoreCase);
}

namespace PrimeForge;

/// <summary>
/// Deterministic rule-based dependency parser for a core subset of English:
/// subject / verb group / objects / complements, prepositional phrases, possessives ('s, my, of), adjectives
/// with intensifiers and comparatives, negation, modals, tense/aspect/voice, existential "there", time
/// expressions, questions (reordered to declarative order), and clause structure: subordinate (advcl),
/// complement (ccomp, with or without "that"), infinitive (xcomp), coordinate (conj) and relative (relcl) clauses.
/// Every decision is a fixed rule; ambiguous input gets the same parse every time.
/// </summary>
public class SyntaxParser : ISyntaxParser
{
    private static readonly HashSet<string> ComplementTakingPrimes = new(StringComparer.OrdinalIgnoreCase)
    { "THINK", "KNOW", "SAY", "FEEL", "SEE", "HEAR" };

    private static readonly HashSet<string> LinkingVerbs = new(StringComparer.OrdinalIgnoreCase)
    { "be", "feel", "seem", "look", "become", "appear", "sound", "taste", "smell", "get", "grow", "turn", "stay", "remain" };

    private readonly ITokenizer _tokenizer;
    private readonly PosTagger _tagger = new();
    private int _syntheticCounter;

    public SyntaxParser(ITokenizer tokenizer)
    {
        _tokenizer = tokenizer;
    }

    public SyntaxTreeNode Parse(string sentence) =>
        ParseSentences(sentence).FirstOrDefault() ?? new SyntaxTreeNode { NodeId = "n0", DepRole = "root", Features = { ["mood"] = "fragment" } };

    public List<SyntaxTreeNode> ParseSentences(string text)
    {
        var words = _tokenizer.Tokenize(text);
        var sentences = new List<SyntaxTreeNode>();
        var current = new List<string>();
        foreach (var word in words)
        {
            current.Add(word);
            if (word is "." or "!" or "?")
            {
                AddSentence(current);
                current = new List<string>();
            }
        }
        AddSentence(current);
        return sentences;

        void AddSentence(List<string> sentenceWords)
        {
            if (sentenceWords.All(w => w.Length == 1 && !char.IsLetterOrDigit(w[0]))) return;
            var root = ParseSentence(sentenceWords);
            root.Features["sentenceIndex"] = sentences.Count.ToString();
            sentences.Add(root);
        }
    }

    private SyntaxTreeNode ParseSentence(List<string> words)
    {
        _syntheticCounter = 0;
        var tagged = _tagger.Tag(words);
        var terminator = tagged.Count > 0 && tagged[^1].Text is "." or "!" or "?" ? tagged[^1].Text : ".";
        var tokens = tagged.Where(t => t.Text is not ("\"" or "(" or ")" or "." or "!" or "?" or ";" or ":")).ToList();

        tokens = WithoutNegatedAsides(tokens);

        var mood = terminator == "?" ? "interrogative"
            : tokens.Count > 0 && tokens[0].Tag is "VB" or "VBP" && tokens[0].Lemma != "be" && tokens[0].Features.GetValueOrDefault("rule") == "verb" ? "imperative"
            : "declarative";

        string? whWord = null;
        var earlier = false;
        string? change = null;
        if (mood == "interrogative")
        {
            tokens = WithoutHistory(tokens, out earlier, out change);
            tokens = ReorderQuestion(tokens, out whWord);
        }
        else tokens = UndoQuotativeInversion(tokens);

        var root = tokens.Count == 0
            ? new SyntaxTreeNode { NodeId = "n0", DepRole = "root" }
            : ParseClause(tokens, "root", inheritedSubject: null, imperative: mood == "imperative");

        var read = Flatten(root).SelectMany(n => Enumerable.Range(n.TokenStart, Math.Max(1, n.TokenEnd - n.TokenStart + 1))).ToHashSet();
        // The "named" of "a dog named Rex" is read: it is what joins the two
        var joined = Flatten(root).Any(n => n.DepRole == "appos");
        root.Features["unread"] = string.Join(" ", tokens
            .Where(t => (t.IsNominal || t.IsVerb || t.IsAdjective) && !read.Contains(t.Index) && !(joined && t.Text.ToLowerInvariant() is "named" or "called"))
            .Select(t => t.Text)
            .Concat(Flatten(root).Where(n => n.DepRole == "dep").Select(n => n.Label)).Distinct());
        root.Features["mood"] = mood;
        root.Features["text"] = Tokenizer.Detokenize(words);
        if (whWord != null) root.Features["wh"] = whWord;
        if (earlier) root.Features["earlier"] = "true";
        if (change != null) root.Features["change"] = change;
        return root;
    }

    /// <summary>
    /// "No longer hungry, Rex slept", "Rex, not Max, barked", "Dustin has a dog, not a cat": the negation belongs to the
    /// aside between the commas, not to the clause. The tree has no place for an aside yet, so it is left unread.
    /// </summary>
    private static List<TaggedToken> WithoutNegatedAsides(List<TaggedToken> tokens)
    {
        static bool IsVerbal(TaggedToken t) => t.IsVerb || t.Tag == "MD";
        var kept = new List<TaggedToken>();
        for (var start = 0; start < tokens.Count;)
        {
            var end = tokens.FindIndex(start, t => t.Text == ",");
            if (end < 0) end = tokens.Count;
            var part = tokens.GetRange(start, end - start);
            var aside = part.Count > 1 && part[0].Tag == "NEG" && !part.Any(IsVerbal);
            if (aside && kept.Count > 0) kept.RemoveAt(kept.Count - 1); // the comma that opened it
            else if (!aside) kept.AddRange(part);
            if (end < tokens.Count && !(aside && kept.Count == 0) && !(aside && !kept.Any(IsVerbal))) kept.Add(tokens[end]);
            start = end + 1;
        }
        return kept.Any(IsVerbal) ? kept : tokens;
    }

    private static IEnumerable<SyntaxTreeNode> Flatten(SyntaxTreeNode node) => node.Children.SelectMany(Flatten).Prepend(node);

    // ------------------------------------------------------------------ questions

    /// <summary>
    /// Questions about how things came to be are questions about a state, asked of its history: "What did John own before?" is
    /// "What did John own?", and "When did John stop owning it?" is "When did John own it?", asked of the end.
    /// </summary>
    private static List<TaggedToken> WithoutHistory(List<TaggedToken> tokens, out bool earlier, out string? change)
    {
        (earlier, change) = (false, null);
        var list = new List<TaggedToken>(tokens);
        if (list.Count > 3 && list[^1].Lower is "before" or "previously" or "earlier")
        {
            list.RemoveAt(list.Count - 1);
            earlier = true;
        }
        if (list.Count < 5 || list[0].Lower != "when" || list[1].Lemma != "do") return list;
        for (var i = 3; i + 1 < list.Count; i++)
        {
            var kind = list[i].Lower switch { "stop" or "quit" or "cease" => Changes.End, "start" or "begin" => Changes.Begin, _ => null };
            var next = list[i + 1];
            if (kind == null || Lexicon.VerbForm(next.Text) is not { Tag: "VBG" } verb) continue;
            change = kind;
            list.RemoveAt(i);
            if (verb.Lemma == "be")
            {
                list.RemoveAt(i);
                list[1] = new TaggedToken { Index = list[1].Index, Text = "was", Tag = "VBD", Lemma = "be", Features = list[1].Features };
            }
            else list[i] = new TaggedToken { Index = next.Index, Text = verb.Lemma, Tag = "VB", Lemma = verb.Lemma };
            break;
        }
        return list;
    }

    /// <summary>"Is Sundance a dog" → "Sundance Is a dog"; "Where is Sundance" → "Sundance is where"; "What does Dustin have" → "Dustin does have what".</summary>
    private static List<TaggedToken> ReorderQuestion(List<TaggedToken> tokens, out string? whWord)
    {
        whWord = null;
        var list = new List<TaggedToken>(tokens);
        TaggedToken? wh = null;

        // A wh-phrase ("which dog", "what color", "how many cats", "how big") moves as a whole
        var phraseEnd = PosTagger.WhPhraseEnd(list);
        if (phraseEnd > 1)
        {
            var phrase = list.GetRange(0, phraseEnd);
            whWord = phrase[0].Lower == "how" && phrase[1].Lower is "many" or "much" ? $"how {phrase[1].Lower}" : phrase[0].Lower;
            var rest = list.Skip(phraseEnd).ToList();
            if (!AsksForObject(phrase, rest)) return list; // "Which dog barked?", "Which animal is brown?": the phrase is the subject
            var aux = rest[0];
            rest.RemoveAt(0);
            rest.Insert(FirstNounPhraseEnd(rest), aux);
            rest.AddRange(phrase);
            return rest;
        }

        if (list.Count > 0 && list[0].Tag is "WP" or "WRB")
        {
            wh = list[0];
            whWord = wh.Lower;
            // "Who has a dog?" / "What happened?" — the wh-word is the subject, already in declarative order.
            // "Who is Dustin?" / "What does Dustin have?" — an auxiliary + noun phrase follows, so it is not.
            // "Who has a dog?" — has is the main verb unless a participle follows ("What has Dustin eaten?")
            var auxThenSubject = list.Count > 2 && IsAuxiliary(list[1]) && StartsNounPhraseAt(list, 2)
                && (list[1].Lemma != "have" || list.Skip(2).Any(t => t.Tag == "VBN"));
            if (wh.Tag == "WP" && list.Count > 1 && list[1].IsFiniteVerb && !auxThenSubject) return list;
            list.RemoveAt(0);
        }

        if (list.Count > 1 && (IsAuxiliary(list[0]) || list[0].Lemma == "be") && StartsNounPhraseAt(list, 1))
        {
            var aux = list[0];
            list.RemoveAt(0);
            list.Insert(FirstNounPhraseEnd(list), aux);
        }

        if (wh != null)
        {
            // wh adverbs and object wh-pronouns go to the end, where the parser treats them as complement/object/adjunct
            list.Add(wh);
        }
        return list;
    }

    /// <summary>"the teacher" right after a name, with something still to be said of him: "Is Dustin the teacher tired?", not "Is Dustin the teacher?".</summary>
    private static bool DescribesName(List<TaggedToken> toks, int i) =>
        i + 2 < toks.Count && toks[i].Lower == "the" && toks[i + 1].Tag == "NN" && (toks[i + 2].IsVerb || toks[i + 2].Tag == "MD" || toks[i + 2].IsAdjective || toks[i + 2].Tag is "DT" or "IN" && toks[i + 2].Lower != "of");

    /// <summary>End (exclusive) of the noun phrase starting at 0: determiners/adjectives, then one head (name, nouns or pronoun), plus 's chains.</summary>
    private static int FirstNounPhraseEnd(List<TaggedToken> list)
    {
        var j = 0;
        while (true)
        {
            while (j < list.Count && list[j].Tag is "DT" or "PRP$" or "CD" or "JJ" or "JJR" or "JJS" && !(list[j].IsAdjective && (j + 1 >= list.Count || !list[j + 1].IsNoun && !list[j + 1].IsAdjective))) j++;
            if (j < list.Count && list[j].Tag is "PRP" or "EX") return j + 1;
            var startHead = j;
            var proper = j < list.Count && list[j].Tag is "NNP" or "NNPS";
            while (j < list.Count && (proper ? list[j].Tag is "NNP" or "NNPS" : list[j].Tag is "NN" or "NNS"))
            {
                // A plural ends the head: "Are dogs animals?" is dogs + animals, while "dog food" stays one noun
                if (list[j++].Tag == "NNS" && !proper) break;
            }
            if (j == startHead) return Math.Max(j, 1);
            if (j < list.Count && list[j].Tag == "POS") { j++; continue; }
            if (proper && DescribesName(list, j)) return j + 2;
            // "Is my brother Dustin tired?": the name is part of the subject when more follows it, but not in "Is the capital Paris?"
            if (!proper && list[j - 1].Tag == "NN" && j + 1 < list.Count && list[j].Tag == "NNP" && list[j + 1].Text is not ("?" or "." or ","))
            {
                while (j < list.Count && list[j].Tag == "NNP") j++;
                return j;
            }
            // "Can dogs and cats live together?" — a coordinated subject is one noun phrase
            if (j + 1 < list.Count && list[j].Tag == "CC" && StartsNounPhrase(list[j + 1])) { j++; continue; }
            return j;
        }
    }

    /// <summary>
    /// After an opening wh-phrase, an auxiliary + subject means the phrase is the object or complement:
    /// "Which dog does Dustin have?", "What color is Rex?", "How big is Rex?". With be, a following indefinite or bare
    /// noun phrase is the complement and the phrase the subject ("Which animals are dogs?"), unless the phrase names a
    /// dimension or kind ("What color are crows?", "What kind of animal is Rex?").
    /// </summary>
    private static bool AsksForObject(List<TaggedToken> phrase, List<TaggedToken> rest)
    {
        if (rest.Count < 2 || !IsAuxiliary(rest[0]) || !StartsNounPhraseAt(rest, 1)) return false;
        if (rest[0].Lemma == "have" && !rest.Skip(1).Any(t => t.Tag == "VBN")) return false; // "Which dog has a bone?"
        if (rest[0].Lemma != "be" || phrase[0].Lower == "how") return true;
        var head = phrase.LastOrDefault(t => t.IsNoun);
        if (head != null && (Lexicon.DimensionNouns.ContainsKey(head.Lemma) || phrase.Any(t => Lexicon.InNounClass(t.Lemma, "kind")))) return true;
        var next = rest[1];
        return !(next.Lower is "a" or "an" || next.Tag is "NN" or "NNS" || next.IsAdjective);
    }

    private static bool IsAuxiliary(TaggedToken t) => t.Tag == "MD" || t.IsVerb && t.Lemma is "be" or "have" or "do";

    private static bool StartsNounPhrase(TaggedToken t) => t.Tag is "DT" or "PRP" or "PRP$" or "CD" or "NNP" or "NN" or "NNS" or "JJ" or "EX";

    /// <summary>An adjective starts a noun phrase only when a noun follows it: "Are big dogs friendly?" but not "Who is happy?".</summary>
    private static bool StartsNounPhraseAt(List<TaggedToken> list, int i)
    {
        if (!StartsNounPhrase(list[i])) return false;
        if (!list[i].IsAdjective) return true;
        var j = i;
        while (j < list.Count && (list[j].IsAdjective || list[j].Tag is "CC" or "RB")) j++;
        return j < list.Count && list[j].IsNoun;
    }

    // ------------------------------------------------------------------ clause segmentation

    private record SubClause(string Relation, TaggedToken? Marker, List<TaggedToken> Tokens, TaggedToken? AttachTo);

    private SyntaxTreeNode ParseClause(List<TaggedToken> toks, string relation, SyntaxTreeNode? inheritedSubject, bool imperative = false,
        SyntaxTreeNode? inheritedObject = null)
    {
        var core = new List<TaggedToken>();
        var subs = new List<SubClause>();
        var i = 0;
        var n = toks.Count;

        // Leading subordinate clause: "If it rains, the ground is wet." / "Because Sundance barked Dustin woke"
        if (n > 0 && toks[0].Tag == "SC")
        {
            var comma = toks.FindIndex(1, t => t.Text == ",");
            var end = comma > 0 ? comma : FindSecondClauseStart(toks, 1);
            if (end > 1 && end < n)
            {
                subs.Add(new SubClause(toks[0].Lemma == "that" ? "ccomp" : "advcl", toks[0], toks.GetRange(1, end - 1), null));
                i = comma > 0 ? comma + 1 : end;
            }
        }

        for (; i < n; i++)
        {
            var t = toks[i];
            var next = i + 1 < n ? toks[i + 1] : null;
            var rest = i + 1 < n ? toks.GetRange(i + 1, n - i - 1) : new List<TaggedToken>();

            if (t.Tag == "SC" && core.Count > 0)
            {
                AddEmbedded(subs, t.Lemma == "that" ? "ccomp" : "advcl", t, rest);
                break;
            }
            if (t.Tag == "TO" && next != null && next.IsVerb)
            {
                subs.Add(new SubClause("xcomp", t, rest, null));
                break;
            }
            if (t.Tag == "CC" && HasVerb(core) && next != null && (ClauseStartsAt(toks, i + 1) || next.IsFiniteVerb || next.IsVerb && next.Tag != "VBG"))
            {
                subs.Add(new SubClause("conj", t, rest, null));
                break;
            }
            if (t.Text == ",")
            {
                if (HasVerb(core) && next != null && (ClauseStartsAt(toks, i + 1) || next.Tag == "CC" && ClauseStartsAt(toks, i + 2)))
                {
                    var conjTokens = next.Tag == "CC" ? toks.GetRange(i + 2, n - i - 2) : rest;
                    subs.Add(new SubClause("conj", next.Tag == "CC" ? next : null, conjTokens, null));
                    break;
                }
                if (HasVerb(core) && next?.Tag == "SC")
                {
                    continue;
                }
                continue; // list / appositive comma
            }
            if ((t.Tag == "WDT" || t.Tag == "WP" && core.Count > 0 && core[^1].IsNoun) && core.Count > 0 && core[^1].IsNominal)
            {
                var end = RelativeClauseEnd(toks, i + 1);
                subs.Add(new SubClause("relcl", t, toks.GetRange(i + 1, end - i - 1), core[^1]));
                i = end < n && toks[end].Text == "," ? end : end - 1;
                continue;
            }
            if (t.IsVerb && ComplementTakingPrimes.Contains(t.Features.GetValueOrDefault("prime", "")) && !HasVerb(core)
                && next != null && next.Tag != "SC" && ClauseStartsAt(toks, i + 1))
            {
                core.Add(t);
                AddEmbedded(subs, t.Features.ContainsKey("directSpeech") ? "ccomp:direct" : "ccomp", null, rest);
                break;
            }
            core.Add(t);
        }

        var node = BuildClause(core, relation, inheritedSubject, imperative, out var tokenNodes);
        if (inheritedObject != null && node.ChildWith("dobj") == null && node.ChildWith("nsubj") != null && !node.Children.Any(c => c.NodeId == inheritedObject.NodeId))
            node.Children.Add(Inherit(inheritedObject, "dobj"));

        var subjectForChildren = node.ChildWith("nsubj") ?? node.ChildWith("nsubjpass") ?? inheritedSubject;
        foreach (var sub in subs)
        {
            if (sub.Tokens.Count == 0) continue;
            SyntaxTreeNode child;
            if (sub.Relation == "relcl" && sub.AttachTo != null && tokenNodes.TryGetValue(sub.AttachTo.Index, out var head))
            {
                // "the dog that barked" → dog is the subject; "the dog that Dustin saw" → dog is the object
                var relativeIsSubject = sub.Tokens[0].IsVerb || sub.Tokens[0].Tag is "MD" or "NEG";
                child = ParseClause(sub.Tokens, "relcl", relativeIsSubject ? head : null, inheritedObject: relativeIsSubject ? null : head);
                if (sub.Marker != null) child.Children.Add(Leaf(sub.Marker, "mark"));
                head.Children.Add(child);
                continue;
            }
            var inherit = sub.Relation is "xcomp" or "conj" ? subjectForChildren : null;
            var direct = sub.Relation == "ccomp:direct";
            child = ParseClause(sub.Tokens, direct ? "ccomp" : sub.Relation, inherit);
            if (direct) child.Features["directSpeech"] = "true";
            if (sub.Marker != null) child.Children.Add(Leaf(sub.Marker, sub.Relation == "conj" ? "cc" : "mark"));
            node.Children.Add(child);
        }
        return node;
    }

    /// <summary>
    /// Adds an embedded clause. ", but/and + new clause" after it belongs to the outer clause:
    /// "Anna thinks the cats are afraid, but I know that they love him" — I know is not part of what Anna thinks.
    /// </summary>
    private static void AddEmbedded(List<SubClause> subs, string relation, TaggedToken? marker, List<TaggedToken> rest)
    {
        for (var k = 0; k + 2 < rest.Count; k++)
        {
            if (rest[k].Text == "," && rest[k + 1].Tag == "CC" && ClauseStartsAt(rest, k + 2))
            {
                subs.Add(new SubClause(relation, marker, rest.GetRange(0, k), null));
                subs.Add(new SubClause("conj", rest[k + 1], rest.GetRange(k + 2, rest.Count - k - 2), null));
                return;
            }
        }
        subs.Add(new SubClause(relation, marker, rest, null));
    }

    /// <summary>"I am tired, said the boy." → "the boy said I am tired" (quotative inversion in dialogue).</summary>
    private static List<TaggedToken> UndoQuotativeInversion(List<TaggedToken> tokens)
    {
        var comma = tokens.FindLastIndex(t => t.Text == ",");
        if (comma <= 0 || comma >= tokens.Count - 2 || tokens.Count - comma > 6) return tokens;
        var tail = tokens.Skip(comma + 1).ToList();
        var verbIndex = tail.FindIndex(t => Lexicon.VerbForm(t.Text) is { } v && Lexicon.VerbPrime(v.Lemma) == "SAY");
        if (verbIndex < 0) return tokens;

        var verb = tail[verbIndex];
        var (lemma, _) = Lexicon.VerbForm(verb.Text)!.Value;
        var speaker = tail.Where((_, k) => k != verbIndex).ToList();
        if (speaker.Count == 0 || !speaker.Any(t => t.IsNoun || t.Tag == "PRP")) return tokens;

        verb.Tag = Lexicon.VerbForm(verb.Text)!.Value.Tag == "VBD" ? "VBD" : "VBZ";
        verb.Lemma = lemma;
        verb.Features["prime"] = "SAY";
        verb.Features["directSpeech"] = "true";
        foreach (var t in speaker.Where(t => t.Tag.StartsWith("VB"))) { t.Tag = "NN"; t.Lemma = Lexicon.NounLemma(t.Text, out _); }
        return speaker.Append(verb).Concat(tokens.Take(comma)).ToList();
    }

    private static bool HasVerb(List<TaggedToken> core) => core.Any(t => t.IsVerb || t.Tag == "MD");

    /// <summary>Tokens from <paramref name="start"/> are [noun phrase] + finite verb (a new clause with its own subject).</summary>
    private static bool ClauseStartsAt(List<TaggedToken> toks, int start)
    {
        var j = start;
        var sawHead = false;
        while (j < toks.Count && (toks[j].Tag is "DT" or "PRP$" or "CD" or "JJ" or "JJR" or "JJS" or "POS" or "RB" && !sawHead
                                  || toks[j].IsNoun || toks[j].Tag is "PRP" or "EX" or "WP"))
        {
            if (toks[j].IsNoun || toks[j].Tag is "PRP" or "EX" or "WP") sawHead = true;
            j++;
        }
        while (j < toks.Count && toks[j].Tag is "RB" or "NEG") j++;
        return sawHead && j < toks.Count && (toks[j].IsFiniteVerb || toks[j].Tag == "MD");
    }

    private static int FindSecondClauseStart(List<TaggedToken> toks, int from)
    {
        var sawVerb = false;
        for (var j = from; j < toks.Count; j++)
        {
            if (toks[j].IsVerb || toks[j].Tag == "MD") sawVerb = true;
            else if (sawVerb && ClauseStartsAt(toks, j)) return j;
        }
        return toks.Count;
    }

    /// <summary>A relative clause ends at a comma, or where a second finite verb group starts (the main clause's verb).</summary>
    private static int RelativeClauseEnd(List<TaggedToken> toks, int start)
    {
        var seenVerb = false;
        for (var j = start; j < toks.Count; j++)
        {
            var t = toks[j];
            if (t.Text == ",") return j;
            var prev = toks[j - 1];
            var prevIsAuxiliary = prev.Tag is "MD" or "NEG" or "CC" or "RB" || prev.IsVerb && prev.Lemma is "be" or "have" or "do";
            if ((t.IsFiniteVerb || t.Tag == "MD") && seenVerb && !prevIsAuxiliary)
                return j;
            if (t.IsVerb || t.Tag == "MD") seenVerb = true;
        }
        return toks.Count;
    }

    // ------------------------------------------------------------------ phrase chunks

    private class NounPhrase
    {
        public TaggedToken Head = null!;
        public List<TaggedToken> HeadTokens = new();
        public List<TaggedToken> Compounds = new();
        public List<TaggedToken> Determiners = new();
        public List<TaggedToken> Numbers = new();
        public List<(TaggedToken Adjective, List<TaggedToken> Intensifiers)> Adjectives = new();
        public NounPhrase? Possessor;
        public TaggedToken? PossessivePronoun;
        public List<(TaggedToken Preposition, NounPhrase Object)> OfPhrases = new();
        public List<NounPhrase> Conjuncts = new();
        public TaggedToken? Coordinator;
        public bool AdjectiveHead;

        /// <summary>"my sister Anna" / "a dog named Rex": the common-noun description of a named head.</summary>
        public NounPhrase? Appositive;

        /// <summary>"one of the cats": a part of the group named by the of-phrase.</summary>
        public bool Partitive;

        /// <summary>"what kind of animal": the question asks for a kind of the of-phrase's noun.</summary>
        public bool KindOf;
    }

    private class VerbGroup
    {
        public List<TaggedToken> Tokens = new();
        public TaggedToken Main = null!;
        public List<TaggedToken> Auxiliaries = new();
        public TaggedToken? Modal;
        public TaggedToken? Negation;
        public List<TaggedToken> Adverbs = new();
    }

    private class Chunk
    {
        public string Kind = string.Empty; // NP VG ADJP PP ADV NEG EX TIME
        public NounPhrase? Np;
        public VerbGroup? Vg;
        public SyntaxTreeNode? Node;
        public TaggedToken? Token;
        public TaggedToken? Preposition;
    }

    private SyntaxTreeNode BuildClause(List<TaggedToken> core, string relation, SyntaxTreeNode? inheritedSubject, bool imperative,
        out Dictionary<int, SyntaxTreeNode> tokenNodes)
    {
        tokenNodes = new Dictionary<int, SyntaxTreeNode>();
        var chunks = ChunkClause(core);
        var vgIndex = chunks.FindIndex(c => c.Kind == "VG");

        if (vgIndex < 0)
        {
            // Fragment: no verb. Root it at the first content chunk.
            var first = chunks.FirstOrDefault(c => c.Kind == "NP") ?? chunks.FirstOrDefault();
            var fragment = first?.Np != null ? NounNode(first.Np, relation, tokenNodes)
                : first?.Node ?? new SyntaxTreeNode { NodeId = Synthetic(), DepRole = relation };
            fragment.DepRole = relation;
            fragment.Features["fragment"] = "true";
            return fragment;
        }

        var vg = chunks[vgIndex].Vg!;
        var verb = VerbNode(vg, relation);
        var pre = chunks.Take(vgIndex).ToList();
        var post = chunks.Skip(vgIndex + 1).ToList();
        var isBe = vg.Main.Lemma == "be";
        var passive = verb.Feature("voice") == "passive";
        var existential = pre.Any(c => c.Kind == "EX");
        if (existential)
        {
            verb.Features["existential"] = "true";
            verb.Children.Add(Leaf(pre.First(c => c.Kind == "EX").Token!, "expl"));
        }

        // Subject: the last noun phrase before the verb; earlier PPs/adverbs/time attach to the verb
        var subjectChunk = pre.LastOrDefault(c => c.Kind == "NP");
        if (subjectChunk != null && !existential)
        {
            var subjectNode = NounNode(subjectChunk.Np!, passive ? "nsubjpass" : "nsubj", tokenNodes);
            verb.Children.Add(subjectNode);
            // PPs right after the subject and before the verb modify the subject ("the cup on the table is red")
            var afterSubject = pre.SkipWhile(c => c != subjectChunk).Skip(1);
            foreach (var pp in afterSubject.Where(c => c.Kind == "PP")) subjectNode.Children.Add(pp.Node!);
            foreach (var other in pre.TakeWhile(c => c != subjectChunk)) AttachAdjunct(verb, other, tokenNodes);
        }
        else
        {
            foreach (var other in pre.Where(c => c.Kind != "EX" && c.Kind != "NP")) AttachAdjunct(verb, other, tokenNodes);
            if (existential && post.FirstOrDefault(c => c.Kind == "NP") is { } existentialSubject)
            {
                verb.Children.Add(NounNode(existentialSubject.Np!, "nsubj", tokenNodes));
                post.Remove(existentialSubject);
            }
            else if (inheritedSubject != null)
            {
                verb.Children.Add(Inherit(inheritedSubject, passive ? "nsubjpass" : "nsubj"));
            }
            else if (imperative && relation == "root")
            {
                verb.Children.Add(new SyntaxTreeNode
                {
                    NodeId = Synthetic(), Label = "you", Lemma = "you", PosTag = "PRP", DepRole = "nsubj",
                    Features = { ["pronoun"] = "true", ["deixis"] = "addressee", ["implicit"] = "true", ["person"] = "2" }
                });
            }
        }

        var nounPhrases = post.Where(c => c.Kind == "NP").ToList();
        var linking = LinkingVerbs.Contains(vg.Main.Lemma);
        for (var k = 0; k < nounPhrases.Count; k++)
        {
            string role;
            if (isBe) role = k == 0 ? "attr" : "npadvmod";
            else if (passive) role = "dobj";
            else if (nounPhrases.Count >= 2 && k == 0 && Adjacent(post, nounPhrases[0], nounPhrases[1])) role = "iobj";
            else role = "dobj";
            verb.Children.Add(NounNode(nounPhrases[k].Np!, role, tokenNodes));
        }

        SyntaxTreeNode? lastAdjective = null;
        foreach (var chunk in post)
        {
            switch (chunk.Kind)
            {
                case "NP":
                    break;
                case "ADJP":
                    chunk.Node!.DepRole = isBe || linking ? "acomp" : "advmod";
                    verb.Children.Add(chunk.Node);
                    lastAdjective = chunk.Node;
                    break;
                case "PP" when chunk.Preposition?.Lower == "than" && lastAdjective != null:
                    lastAdjective.Children.Add(chunk.Node!);
                    break;
                case "PP" when chunk.Preposition?.Lower == "by" && passive:
                    chunk.Node!.DepRole = "agent";
                    verb.Children.Add(chunk.Node);
                    break;
                default:
                    AttachAdjunct(verb, chunk, tokenNodes);
                    break;
            }
        }
        return verb;
    }

    private static bool Adjacent(List<Chunk> chunks, Chunk a, Chunk b) => chunks.IndexOf(b) == chunks.IndexOf(a) + 1;

    private void AttachAdjunct(SyntaxTreeNode verb, Chunk chunk, Dictionary<int, SyntaxTreeNode> tokenNodes)
    {
        switch (chunk.Kind)
        {
            case "PP":
            case "ADV":
            case "TIME":
            case "ADJP":
                verb.Children.Add(chunk.Node!);
                break;
            case "NEG":
                verb.Features["negated"] = "true";
                verb.Children.Add(Leaf(chunk.Token!, "neg"));
                break;
            case "NP":
                verb.Children.Add(NounNode(chunk.Np!, "npadvmod", tokenNodes));
                break;
        }
    }

    private List<Chunk> ChunkClause(List<TaggedToken> toks)
    {
        var chunks = new List<Chunk>();
        var i = 0;
        while (i < toks.Count)
        {
            var t = toks[i];
            if (TryTime(toks, ref i) is { } time) { chunks.Add(new Chunk { Kind = "TIME", Node = time }); continue; }
            if (t.Tag == "EX") { chunks.Add(new Chunk { Kind = "EX", Token = t }); i++; continue; }
            if (t.Tag is "PUNCT" or "CC" or "SC" or "TO" or "WDT") { i++; continue; }

            if (t.IsVerb || t.Tag == "MD" || t.Tag == "NEG" && i + 1 < toks.Count && (toks[i + 1].IsVerb || toks[i + 1].Tag == "MD"))
            {
                if (chunks.Any(c => c.Kind == "VG"))
                {
                    // A second verb inside one clause the segmenter didn't split (e.g. "saw Sundance run"): kept as a dep leaf
                    chunks.Add(new Chunk { Kind = "ADV", Node = Leaf(t, "dep") });
                    i++;
                    continue;
                }
                chunks.Add(new Chunk { Kind = "VG", Vg = ParseVerbGroup(toks, ref i) });
                continue;
            }

            if (t.Tag == "NEG") { chunks.Add(new Chunk { Kind = "NEG", Token = t }); i++; continue; }

            if (t.Tag == "IN")
            {
                var prep = t;
                i++;
                var np = ParseNounPhrase(toks, ref i);
                var ppNode = new SyntaxTreeNode
                {
                    NodeId = Id(prep), Label = prep.Text.Replace('_', ' '), Lemma = prep.Lower.Replace('_', ' '),
                    PosTag = "IN", DepRole = "prep", TokenStart = prep.Index, TokenEnd = prep.Index
                };
                if (np != null) ppNode.Children.Add(NounNode(np, "pobj", new Dictionary<int, SyntaxTreeNode>()));
                else ppNode.Features["particle"] = "true";
                chunks.Add(new Chunk { Kind = "PP", Node = ppNode, Preposition = prep });
                continue;
            }

            var degree = (Lexicon.Intensifiers.Contains(t.Lower) || IsHowDegree(toks, i)) && i + 1 < toks.Count && toks[i + 1].IsAdjective;
            if (t.Tag is "RB" or "RBR" or "WRB" && !degree)
            {
                chunks.Add(new Chunk { Kind = "ADV", Node = AdverbNode(t) });
                i++;
                continue;
            }

            if ((t.IsAdjective || degree) && !AdjectivesPrecedeNoun(toks, i))
            {
                chunks.Add(new Chunk { Kind = "ADJP", Node = ParseAdjectivePhrase(toks, ref i) });
                continue;
            }

            var phrase = ParseNounPhrase(toks, ref i);
            if (phrase != null) { chunks.Add(new Chunk { Kind = "NP", Np = phrase }); continue; }

            chunks.Add(new Chunk { Kind = "ADV", Node = Leaf(t, "dep") });
            i++;
        }
        return chunks;
    }

    /// <summary>"how" right before an adjective ("Rex is how big"): a degree question.</summary>
    private static bool IsHowDegree(List<TaggedToken> toks, int i) =>
        toks[i].Tag == "WRB" && toks[i].Lower == "how" && i + 1 < toks.Count && toks[i + 1].IsAdjective;

    private static bool AdjectivesPrecedeNoun(List<TaggedToken> toks, int i)
    {
        var j = i;
        while (j < toks.Count && (toks[j].IsAdjective || Lexicon.Intensifiers.Contains(toks[j].Lower) || toks[j].Text == "," || toks[j].Lower == "and" && j + 1 < toks.Count && toks[j + 1].IsAdjective)) j++;
        return j < toks.Count && j > i && (toks[j].IsNoun || toks[j].Tag == "CD");
    }

    private VerbGroup ParseVerbGroup(List<TaggedToken> toks, ref int i)
    {
        var vg = new VerbGroup();
        while (i < toks.Count)
        {
            var t = toks[i];
            if (t.Tag == "MD") { vg.Modal ??= t; vg.Tokens.Add(t); i++; continue; }
            if (t.Tag == "NEG") { vg.Negation ??= t; vg.Tokens.Add(t); i++; continue; }
            if (t.Tag == "RB" && vg.Tokens.Count > 0 && i + 1 < toks.Count && (toks[i + 1].IsVerb || toks[i + 1].Tag == "NEG")
                && !Lexicon.TimeAdverbs.ContainsKey(t.Lower))
            {
                vg.Adverbs.Add(t); vg.Tokens.Add(t); i++; continue;
            }
            if (!t.IsVerb) break;

            // Continue the group only through auxiliaries: be/have/do followed by another verb form
            vg.Tokens.Add(t);
            i++;
            var hasMoreVerbs = i < toks.Count && (toks[i].IsVerb || toks[i].Tag == "NEG" && i + 1 < toks.Count && toks[i + 1].IsVerb
                                                  || toks[i].Tag == "RB" && i + 1 < toks.Count && toks[i + 1].IsVerb);
            if (t.Lemma is "be" or "have" or "do" && hasMoreVerbs) { vg.Auxiliaries.Add(t); continue; }
            vg.Main = t;
            // Trailing negation: "is not", "has not"
            if (i < toks.Count && toks[i].Tag == "NEG") { vg.Negation ??= toks[i]; vg.Tokens.Add(toks[i]); i++; }
            break;
        }
        vg.Main ??= vg.Auxiliaries.LastOrDefault() ?? vg.Modal ?? vg.Tokens.Last();
        if (vg.Auxiliaries.Contains(vg.Main)) vg.Auxiliaries.Remove(vg.Main);
        return vg;
    }

    private static bool StartsTime(List<TaggedToken> toks, int i) =>
        i + 1 < toks.Count && toks[i].Lower is "last" or "next" && Lexicon.InNounClass(Lexicon.NounLemma(toks[i + 1].Lower, out _), "time");

    private NounPhrase? ParseNounPhrase(List<TaggedToken> toks, ref int i)
    {
        var start = i;
        var np = new NounPhrase();

        while (i < toks.Count && toks[i].Tag is "DT" or "PRP$" or "CD")
        {
            var t = toks[i];
            if (t.Tag == "PRP$") np.PossessivePronoun = t;
            else if (t.Tag == "CD") np.Numbers.Add(t);
            else np.Determiners.Add(t);
            i++;
        }

        while (i < toks.Count)
        {
            var intensifiers = new List<TaggedToken>();
            var j = i;
            while (j < toks.Count && (toks[j].Tag is "RB" or "RBR") && Lexicon.Intensifiers.Contains(toks[j].Lower)) intensifiers.Add(toks[j++]);
            if (j < toks.Count && toks[j].IsAdjective && AdjectivesPrecedeNoun(toks, j))
            {
                np.Adjectives.Add((toks[j], intensifiers));
                i = j + 1;
                while (i < toks.Count && (toks[i].Text == "," || toks[i].Lower == "and") && i + 1 < toks.Count && toks[i + 1].IsAdjective) i++;
                continue;
            }
            // "the same", "the other": an adjective after a determiner with no noun is the head
            if (j < toks.Count && toks[j].IsAdjective && np.Determiners.Count > 0 && intensifiers.Count == 0)
            {
                np.Adjectives.Add((toks[j], intensifiers));
                i = j + 1;
            }
            break;
        }

        if (i < toks.Count && toks[i].IsNoun)
        {
            if (toks[i].Tag is "NNP" or "NNPS")
            {
                while (i < toks.Count && toks[i].Tag is "NNP" or "NNPS") np.HeadTokens.Add(toks[i++]);
            }
            else
            {
                // "bought a car last week": the time is not part of the car
                while (i < toks.Count && toks[i].Tag is "NN" or "NNS" && !(np.HeadTokens.Count > 0 && StartsTime(toks, i))) np.HeadTokens.Add(toks[i++]);
            }
            np.Head = np.HeadTokens[^1];
            if (np.Head.Tag is "NN" or "NNS") np.Compounds.AddRange(np.HeadTokens.Take(np.HeadTokens.Count - 1));
        }
        else if (i < toks.Count && toks[i].Tag is "PRP" or "WP" && np.Determiners.Count == 0 && np.Adjectives.Count == 0)
        {
            np.Head = toks[i++];
            np.HeadTokens.Add(np.Head);
        }
        else if (np.Numbers.Count > 0 || np.Determiners.Count > 0 || np.PossessivePronoun != null || np.Adjectives.Count > 0)
        {
            // Pronominal determiner / number / adjective: "some", "two", "the same", "the other"
            if (np.Adjectives.Count > 0) { np.Head = np.Adjectives[^1].Adjective; np.Adjectives.RemoveAt(np.Adjectives.Count - 1); np.AdjectiveHead = true; }
            else if (np.Numbers.Count > 0) { np.Head = np.Numbers[^1]; np.Numbers.RemoveAt(np.Numbers.Count - 1); }
            else if (np.Determiners.Count > 0) { np.Head = np.Determiners[^1]; np.Determiners.RemoveAt(np.Determiners.Count - 1); }
            else { i = start; return null; }
            np.HeadTokens.Add(np.Head);
        }
        else
        {
            i = start;
            return null;
        }

        // Apposition: "my sister Anna" → the name is the head, "sister" describes it
        if (np.Head.Tag is "NN" or "NNS" && i < toks.Count && toks[i].Tag is "NNP" or "NNPS")
        {
            var description = new NounPhrase { Head = np.Head, HeadTokens = np.HeadTokens, Compounds = np.Compounds, Adjectives = np.Adjectives };
            np.HeadTokens = new List<TaggedToken>();
            while (i < toks.Count && toks[i].Tag is "NNP" or "NNPS") np.HeadTokens.Add(toks[i++]);
            np.Head = np.HeadTokens[^1];
            np.Compounds = new List<TaggedToken>();
            np.Adjectives = new();
            np.Determiners.Clear();
            np.Appositive = description;
        }
        // Naming: "an old dog named Rex" / "a cat called Felix"
        else if (i + 1 < toks.Count && toks[i].Lower is "named" or "called" && toks[i + 1].Tag is "NNP" or "NNPS")
        {
            i++;
            var name = new NounPhrase { Possessor = np.Possessor, PossessivePronoun = np.PossessivePronoun, Appositive = np };
            while (i < toks.Count && toks[i].Tag is "NNP" or "NNPS") name.HeadTokens.Add(toks[i++]);
            name.Head = name.HeadTokens[^1];
            np.Possessor = null;
            np.PossessivePronoun = null;
            np.Determiners.Clear();
            np = name;
        }

        // "Dustin the teacher lives in Texas": before the verb, the description belongs to the name
        else if (np.Head.Tag == "NNP" && DescribesName(toks, i) && !toks.Take(start).Any(t => t.IsVerb || t.Tag == "MD"))
        {
            np.Appositive = new NounPhrase { Head = toks[i + 1], HeadTokens = new List<TaggedToken> { toks[i + 1] } };
            i += 2;
        }

        // Possessive chain: Dustin 's dog
        if (i < toks.Count && toks[i].Tag == "POS")
        {
            i++;
            var possessed = ParseNounPhrase(toks, ref i);
            if (possessed != null)
            {
                var innermost = possessed;
                while (innermost.Possessor != null) innermost = innermost.Possessor;
                innermost.Possessor = np;
                return possessed;
            }
        }

        // "of" phrases attach to the noun: the leg of the dog, a kind of animal
        while (i + 1 < toks.Count && toks[i].Lower == "of")
        {
            var save = i;
            i++;
            var obj = ParseNounPhrase(toks, ref i);
            if (obj == null) { i = save; break; }
            np.OfPhrases.Add((toks[save], obj));
        }

        // "What kind of animal is Rex?" asks for an animal kind: the of-phrase's noun is the head
        if (np.Determiners.Any(d => d.Features.ContainsKey("wh")) && Lexicon.InNounClass(np.Head.Lemma, "kind") && np.OfPhrases.Count == 1)
        {
            var asked = np.OfPhrases[0].Object;
            np = new NounPhrase
            {
                Head = asked.Head, HeadTokens = asked.HeadTokens, Compounds = asked.Compounds, Adjectives = asked.Adjectives,
                Determiners = np.Determiners, KindOf = true
            };
        }
        // Partitive: "one of the cats", "some of the dogs" → a cat / some dogs, out of the group
        else if (np.Head.Tag is "CD" or "DT" && np.HeadTokens.Count == 1 && np.OfPhrases.Count == 1 && np.Adjectives.Count == 0)
        {
            var group = np.OfPhrases[0].Object;
            np = new NounPhrase
            {
                Head = group.Head, HeadTokens = group.HeadTokens, Compounds = group.Compounds, Adjectives = group.Adjectives,
                Numbers = np.Head.Tag == "CD" ? new List<TaggedToken> { np.Head } : new List<TaggedToken>(),
                Determiners = np.Head.Tag == "DT" ? new List<TaggedToken> { np.Head } : new List<TaggedToken>(),
                Partitive = true
            };
        }

        // Noun phrase coordination: Dustin and Sundance. Before the clause has a verb, "X and Y are..." is a coordinated subject,
        // not a new clause.
        var verbBefore = toks.Take(start).Any(t => t.IsVerb || t.Tag == "MD");
        if (i + 1 < toks.Count && toks[i].Tag == "CC" && (!verbBefore || !ClauseStartsAt(toks, i + 1)) && !(toks[i + 1].IsVerb || toks[i + 1].Tag == "MD"))
        {
            var save = i;
            np.Coordinator = toks[i];
            i++;
            var conjunct = ParseNounPhrase(toks, ref i);
            if (conjunct == null) { i = save; np.Coordinator = null; }
            else
            {
                np.Conjuncts.Add(conjunct);
                np.Conjuncts.AddRange(conjunct.Conjuncts);
                conjunct.Conjuncts.Clear();
            }
        }
        return np;
    }

    private SyntaxTreeNode ParseAdjectivePhrase(List<TaggedToken> toks, ref int i)
    {
        var intensifiers = new List<TaggedToken>();
        while (i < toks.Count && (Lexicon.Intensifiers.Contains(toks[i].Lower) || IsHowDegree(toks, i)) && !toks[i].IsAdjective) intensifiers.Add(toks[i++]);
        var adjective = toks[Math.Min(i, toks.Count - 1)];
        i++;
        var node = AdjectiveNode(adjective, intensifiers, "acomp");

        // Coordinated adjectives: "big and brown"
        while (i + 1 < toks.Count && toks[i].Lower is "and" or "or" or "," && toks[i + 1].IsAdjective)
        {
            i++;
            var conj = AdjectiveNode(toks[i], new List<TaggedToken>(), "conj");
            node.Children.Add(conj);
            i++;
        }
        return node;
    }

    /// <summary>Recognises time expressions: a long time (ago), for some time, a moment, yesterday, last week, every day, in the morning, two days ago.</summary>
    private SyntaxTreeNode? TryTime(List<TaggedToken> toks, ref int i)
    {
        string Word(int k) => k < toks.Count ? toks[k].Lower : string.Empty;
        var start = i;
        string? key = null;
        string relation = "point";
        var length = 0;

        if (Word(i) == "for" && Word(i + 1) == "a" && Word(i + 2) is "long" or "short" && Word(i + 3) == "time") { key = $"a {Word(i + 2)} time"; relation = "duration"; length = 4; }
        else if (Word(i) == "a" && Word(i + 1) is "long" or "short" && Word(i + 2) == "time") { key = $"a {Word(i + 1)} time"; relation = "duration"; length = 3; }
        else if (Word(i) == "for" && (Word(i + 1) == "some" && Word(i + 2) == "time" || Word(i + 1) == "a" && Word(i + 2) is "while" or "time")) { key = "for some time"; relation = "duration"; length = 3; }
        else if (Word(i) == "some" && Word(i + 1) == "time" && i > 0 && toks[i - 1].IsVerb) { key = "for some time"; relation = "duration"; length = 2; }
        else if (Word(i) is "for" or "in" && Word(i + 1) == "a" && Word(i + 2) == "moment") { key = "moment"; relation = Word(i) == "in" ? "after" : "duration"; length = 3; }
        else if (Word(i) == "at" && Word(i + 1) is "that" or "this" or "the" && Word(i + 2) == "moment") { key = "moment"; length = 3; }
        else if (Word(i) == "a" && Word(i + 1) == "moment") { key = "moment"; relation = "duration"; length = 2; }
        else if (Word(i) is "last" or "next" or "this" && Lexicon.InNounClass(Lexicon.NounLemma(Word(i + 1), out _), "time"))
        { key = $"{Word(i)} {Lexicon.NounLemma(Word(i + 1), out _)}"; relation = Word(i) == "last" ? "before" : Word(i) == "next" ? "after" : "point"; length = 2; }
        else if (Word(i) is "every" or "each" && Lexicon.InNounClass(Lexicon.NounLemma(Word(i + 1), out _), "time"))
        { key = $"every {Lexicon.NounLemma(Word(i + 1), out _)}"; relation = "habitual"; length = 2; }
        else if (Word(i) is "in" or "on" or "at" or "during" && (Word(i + 1) == "the" && Lexicon.InNounClass(Lexicon.NounLemma(Word(i + 2), out _), "time")))
        { key = $"{Word(i)} the {Lexicon.NounLemma(Word(i + 2), out _)}"; length = 3; }
        else if (Word(i) is "at" or "on" && Word(i + 1) is "night" or "monday" or "tuesday" or "wednesday" or "thursday" or "friday" or "saturday" or "sunday")
        { key = $"{Word(i)} {Word(i + 1)}"; length = 2; }
        else if ((toks.ElementAtOrDefault(i)?.Tag == "CD" || Word(i) is "a" or "many" or "some" or "few") && Lexicon.InNounClass(Lexicon.NounLemma(Word(i + 1), out _), "time") && Word(i + 2) == "ago")
        { key = $"{Word(i)} {Word(i + 1)} ago"; relation = "before"; length = 3; }
        else if (toks.ElementAtOrDefault(i)?.Tag == "RB" && Lexicon.TimeAdverbs.TryGetValue(Word(i), out var adverb) && Word(i) != "before")
        {
            key = adverb;
            relation = adverb switch
            {
                "yesterday" or "ago" or "recently" or "already" => "before",
                "tomorrow" or "soon" or "later" or "after" or "tonight" => "after",
                "now" or "today" => "now",
                "always" or "often" or "sometimes" => "habitual",
                _ => "point"
            };
            length = 1;
        }

        if (key == null) return null;
        if (Word(i + length) == "ago" && relation != "before") { relation = "before"; key += " ago"; length++; }
        i = start + length;
        return new SyntaxTreeNode
        {
            NodeId = Id(toks[start]), Label = string.Join(' ', toks.Skip(start).Take(length).Select(t => t.Text)), Lemma = key,
            PosTag = "TIME", DepRole = "npadvmod", TokenStart = toks[start].Index, TokenEnd = toks[start + length - 1].Index,
            Features = { ["time"] = key, ["timeRelation"] = relation }
        };
    }

    // ------------------------------------------------------------------ node builders

    private SyntaxTreeNode VerbNode(VerbGroup vg, string relation)
    {
        var main = vg.Main;
        var node = new SyntaxTreeNode
        {
            NodeId = Id(main), Label = main.Text, Lemma = main.Lemma, PosTag = main.Tag, DepRole = relation,
            TokenStart = vg.Tokens.First().Index, TokenEnd = vg.Tokens.Last().Index
        };

        var first = vg.Tokens.FirstOrDefault(t => t.IsVerb || t.Tag == "MD") ?? main;
        var future = vg.Modal?.Lemma is "will" or "shall" || vg.Modal?.Lower is "will" or "shall" or "'ll";
        node.Features["tense"] = future ? "future" : first.Tag == "VBD" ? "past" : "present";
        var progressive = vg.Auxiliaries.Any(a => a.Lemma == "be") && main.Tag == "VBG";
        var perfect = vg.Auxiliaries.Any(a => a.Lemma == "have") && main.Tag == "VBN";
        node.Features["aspect"] = progressive && perfect ? "perfect-progressive" : progressive ? "progressive" : perfect ? "perfect" : "simple";
        node.Features["voice"] = vg.Auxiliaries.Any(a => a.Lemma is "be" or "get") && main.Tag == "VBN" && main.Lemma != "be" ? "passive" : "active";
        // "Maybe they can." — a bare modal is an elided verb phrase, not an action called "can"
        if (main.Tag == "MD") node.Features["ellipsis"] = "true";
        node.Features["prime"] = main.Tag == "MD" ? string.Empty : Lexicon.VerbPrime(node.Lemma);
        if (vg.Negation != null) node.Features["negated"] = "true";
        if (vg.Modal != null)
        {
            node.Features["modal"] = vg.Modal.Lemma;
            if (Lexicon.Modals.TryGetValue(vg.Modal.Lower, out var modalPrime) && modalPrime != null) node.Features["modalPrime"] = modalPrime;
        }

        foreach (var aux in vg.Auxiliaries) node.Children.Add(Leaf(aux, "aux"));
        if (vg.Modal != null) node.Children.Add(Leaf(vg.Modal, "aux"));
        if (vg.Negation != null) node.Children.Add(Leaf(vg.Negation, "neg"));
        foreach (var adverb in vg.Adverbs) node.Children.Add(AdverbNode(adverb));
        return node;
    }

    private SyntaxTreeNode NounNode(NounPhrase np, string role, Dictionary<int, SyntaxTreeNode> tokenNodes)
    {
        var head = np.Head;
        var proper = head.Tag is "NNP" or "NNPS";
        var label = proper ? string.Join(' ', np.HeadTokens.Select(t => t.Text)) : head.Text;
        var lemma = proper ? label : head.Tag is "PRP" or "WP" ? head.Lemma : head.Lemma;
        var node = new SyntaxTreeNode
        {
            NodeId = Id(head), Label = label, Lemma = lemma, PosTag = head.Tag, DepRole = role,
            TokenStart = (np.Determiners.FirstOrDefault() ?? np.PossessivePronoun ?? np.HeadTokens[0]).Index, TokenEnd = head.Index
        };
        tokenNodes[head.Index] = node;
        if (head.Features.ContainsKey("plural") || head.Tag is "NNS" or "NNPS") node.Features["number"] = "plural";
        else node.Features["number"] = "singular";
        if (proper) node.Features["proper"] = "true";
        if (np.AdjectiveHead) node.Features["adjectiveHead"] = "true";

        if (head.Tag is "PRP" or "WP" or "DT" && Lexicon.Pronouns.TryGetValue(head.Lower, out var pronoun))
        {
            node.Features["pronoun"] = "true";
            node.Features["person"] = pronoun.Person.ToString();
            node.Features["number"] = pronoun.Number;
            node.Features["case"] = pronoun.Case;
            if (pronoun.Deixis != null) node.Features["deixis"] = pronoun.Deixis;
            if (pronoun.PrimeConcept != null) node.Features["primeConcept"] = pronoun.PrimeConcept;
            if (pronoun.Quantifier != null) node.Features["quantifier"] = pronoun.Quantifier;
            if (pronoun.Negative) node.Features["negative"] = "true";
            if (pronoun.Gender != null) node.Features["gender"] = pronoun.Gender;
        }
        else if (!proper && Lexicon.NounGenders.TryGetValue(lemma, out var nounGender))
        {
            node.Features["gender"] = nounGender;
        }
        if (head.Tag is "WP" or "WRB" && Lexicon.WhConcepts.TryGetValue(head.Lower, out var whConcept))
        {
            node.Features["wh"] = head.Lower;
            node.Features["primeConcept"] = whConcept;
        }
        if (head.Tag == "DT" && Lexicon.Determiners.TryGetValue(head.Lower, out var pronominal) && pronominal.Quantifier != null)
            node.Features["quantifier"] = pronominal.Quantifier;
        if (head.Tag == "CD") node.Features["quantifier"] = NumberPrime(head.Lower);

        // "which dog", "how many cats", "what kind of animal": the noun is the question's unknown. "many" here asks for
        // a number; it does not say there are many.
        var whDeterminer = np.Determiners.FirstOrDefault(d => d.Features.ContainsKey("wh"));
        if (whDeterminer != null)
        {
            var whWords = np.Determiners.SkipWhile(d => d != whDeterminer).Take(whDeterminer.Lower == "how" ? 2 : 1).Select(d => d.Lower);
            node.Features["wh"] = string.Join(' ', whWords) + (np.KindOf ? " kind" : "");
        }

        foreach (var det in np.Determiners)
        {
            var detNode = Leaf(det, "det");
            if (whDeterminer != null) { node.Children.Add(detNode); continue; }
            if (Lexicon.Determiners.TryGetValue(det.Lower, out var info))
            {
                if (info.Definite) detNode.Features["definite"] = "true";
                if (info.Demonstrative) detNode.Features["demonstrative"] = "true";
                if (info.Quantifier != null) { detNode.Features["quantifier"] = info.Quantifier; node.Features["quantifier"] = info.Quantifier; }
                if (info.Negative) { detNode.Features["negative"] = "true"; node.Features["negative"] = "true"; }
                if (info.Definite) node.Features["definite"] = "true";
            }
            node.Children.Add(detNode);
        }
        foreach (var number in np.Numbers)
        {
            var numberNode = Leaf(number, "nummod");
            numberNode.Features["quantifier"] = NumberPrime(number.Lower);
            node.Features["quantifier"] = numberNode.Features["quantifier"];
            node.Children.Add(numberNode);
        }
        foreach (var compound in np.Compounds) node.Children.Add(Leaf(compound, "compound"));
        foreach (var (adjective, intensifiers) in np.Adjectives) node.Children.Add(AdjectiveNode(adjective, intensifiers, "amod"));

        if (np.PossessivePronoun != null)
        {
            var poss = Leaf(np.PossessivePronoun, "poss");
            if (Lexicon.Pronouns.TryGetValue(np.PossessivePronoun.Lower, out var possessive))
            {
                poss.Lemma = possessive.Lemma;
                poss.Features["pronoun"] = "true";
                poss.Features["person"] = possessive.Person.ToString();
                poss.Features["number"] = possessive.Number;
                if (possessive.Deixis != null) poss.Features["deixis"] = possessive.Deixis;
            }
            node.Features["definite"] = "true";
            node.Children.Add(poss);
        }
        if (np.Possessor != null)
        {
            node.Children.Add(NounNode(np.Possessor, "poss", tokenNodes));
            node.Features["definite"] = "true";
        }
        foreach (var (preposition, obj) in np.OfPhrases)
        {
            var prep = new SyntaxTreeNode
            {
                NodeId = Id(preposition), Label = preposition.Text, Lemma = "of", PosTag = "IN", DepRole = "prep",
                TokenStart = preposition.Index, TokenEnd = preposition.Index
            };
            prep.Children.Add(NounNode(obj, "pobj", tokenNodes));
            node.Children.Add(prep);
        }
        if (np.Appositive != null) node.Children.Add(NounNode(np.Appositive, "appos", tokenNodes));
        if (np.Partitive)
        {
            node.Features["partitive"] = "true";
            if (np.Numbers.Any(n => n.Lower is "one" or "1")) node.Features["number"] = "singular";
        }
        if (np.Coordinator != null) node.Children.Add(Leaf(np.Coordinator, "cc"));
        foreach (var conjunct in np.Conjuncts) node.Children.Add(NounNode(conjunct, "conj", tokenNodes));
        return node;
    }

    private SyntaxTreeNode AdjectiveNode(TaggedToken adjective, List<TaggedToken> intensifiers, string role)
    {
        var node = new SyntaxTreeNode
        {
            NodeId = Id(adjective), Label = adjective.Text, Lemma = adjective.Lemma, PosTag = adjective.Tag, DepRole = role,
            TokenStart = (intensifiers.FirstOrDefault() ?? adjective).Index, TokenEnd = adjective.Index
        };
        if (adjective.Tag == "JJR") node.Features["degree"] = "comparative";
        if (adjective.Tag == "JJS") node.Features["degree"] = "superlative";
        foreach (var intensifier in intensifiers)
        {
            // "How big is Rex?" asks for the degree: the adjective is the question's unknown, not intensified
            if (intensifier.Tag == "WRB")
            {
                node.Features["wh"] = intensifier.Lower;
                continue;
            }
            var mod = Leaf(intensifier, "advmod");
            mod.Features["intensifier"] = "true";
            if (intensifier.Lower is "more" or "most") node.Features["degree"] = intensifier.Lower == "more" ? "comparative" : "superlative";
            node.Children.Add(mod);
        }
        return node;
    }

    private SyntaxTreeNode AdverbNode(TaggedToken t)
    {
        var node = Leaf(t, "advmod");
        var l = t.Lower;
        node.Features["adverbType"] =
            t.Tag == "WRB" ? "wh"
            : Lexicon.TimeAdverbs.ContainsKey(l) ? "time"
            : Lexicon.PlaceAdverbs.ContainsKey(l) ? "place"
            : Lexicon.ModalAdverbs.Contains(l) ? "modal"
            : Lexicon.Intensifiers.Contains(l) ? "intensifier"
            : "manner";
        if (t.Tag == "WRB" && Lexicon.WhConcepts.TryGetValue(l, out var concept))
        {
            node.Features["wh"] = l;
            node.Features["primeConcept"] = concept;
        }
        return node;
    }

    private SyntaxTreeNode Leaf(TaggedToken t, string role) => new()
    {
        NodeId = Id(t), Label = t.Text, Lemma = t.Lemma, PosTag = t.Tag, DepRole = role, TokenStart = t.Index, TokenEnd = t.Index,
        Features = t.Features.Where(f => f.Key != "rule").ToDictionary(f => f.Key, f => f.Value)
    };

    /// <summary>A reference to a node owned by another clause (shared subject); same NodeId, marked inherited.</summary>
    private static SyntaxTreeNode Inherit(SyntaxTreeNode source, string role) => new()
    {
        NodeId = source.NodeId, Label = source.Label, Lemma = source.Lemma, PosTag = source.PosTag, DepRole = role,
        TokenStart = source.TokenStart, TokenEnd = source.TokenEnd,
        Features = new Dictionary<string, string>(source.Features) { ["inherited"] = "true" },
        Children = source.Children.Where(c => c.DepRole is "det" or "poss" or "compound" or "amod" or "conj" or "cc" or "nummod").ToList()
    };

    private static string NumberPrime(string word) => word switch
    {
        "one" or "1" => "ONE",
        "two" or "2" => "TWO",
        _ => "NUMBER"
    };

    private static string Id(TaggedToken t) => $"n{t.Index}";

    private string Synthetic() => $"x{_syntheticCounter++}";
}

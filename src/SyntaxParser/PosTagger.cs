namespace PrimeForge;

public class TaggedToken
{
    public int Index { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Lower => Text.ToLowerInvariant();
    public string Tag { get; set; } = string.Empty;
    public string Lemma { get; set; } = string.Empty;
    public Dictionary<string, string> Features { get; set; } = new();

    public bool IsNoun => Tag is "NN" or "NNS" or "NNP" or "NNPS";
    public bool IsVerb => Tag.StartsWith("VB");
    public bool IsFiniteVerb => Tag is "VBZ" or "VBD" or "VBP" or "MD";
    public bool IsAdjective => Tag is "JJ" or "JJR" or "JJS";
    public bool IsNominal => IsNoun || Tag is "PRP" or "CD";

    public override string ToString() => $"{Text}/{Tag}";
}

/// <summary>
/// Deterministic rule-based part-of-speech tagger (Penn-style tags plus NEG for negation and SC for
/// subordinators/complementizers). Lexicon lookup first, then left-to-right context rules; every rule
/// is local and ordered, so the same sentence always gets the same tags.
/// </summary>
public class PosTagger
{
    private static readonly HashSet<string> PrepositionAdverbs = new(StringComparer.OrdinalIgnoreCase)
    { "inside", "outside", "up", "down", "above", "below", "near", "over", "off", "out", "past", "around", "behind", "underneath" };

    private static readonly HashSet<string> ClauseOrPrepositionWords = new(StringComparer.OrdinalIgnoreCase)
    { "before", "after", "since", "until", "till" };

    private static readonly string[] AttributiveSuffixes = { "y", "ous", "ful", "ive", "ic", "ish", "less", "able", "al", "ent", "ant" };

    private static readonly HashSet<string> ComplementTakingPrimes = new(StringComparer.OrdinalIgnoreCase)
    { "THINK", "KNOW", "SAY", "FEEL", "SEE", "HEAR", "WANT" };

    /// <summary>
    /// Verbs outside those primes that take a that-clause. Listed, because after any other verb "that" points at a thing:
    /// "Dustin fed that dog and it barked".
    /// </summary>
    private static readonly HashSet<string> ClauseTakingVerbs = new(StringComparer.OrdinalIgnoreCase)
    { "plan", "prove", "show", "mean", "decide", "agree", "pray", "seem", "appear", "happen", "demand", "insist", "check" };

    public List<TaggedToken> Tag(IReadOnlyList<string> words)
    {
        var tokens = words.Select((w, i) => new TaggedToken { Index = i, Text = w }).ToList();
        var question = words.Count > 0 && words[^1] == "?";
        var clauseHasVerb = false;
        // "Did Rex eat?", "Can dogs swim?", "Is Rex sleeping?", "What did Rex eat?": the question opens with an inverted
        // auxiliary, so the first verb form after the subject is the main verb even though the clause already has a finite verb
        TaggedToken? invertedAux = null;

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            var prev = i > 0 ? tokens[i - 1] : null;
            var next = i + 1 < tokens.Count ? tokens[i + 1] : null;
            TagOne(tokens, t, prev, next, i, question, clauseHasVerb, invertedAux != null && prev != invertedAux ? invertedAux : null);

            if (question && invertedAux == null && (i == 0 || i == 1 && tokens[0].Tag is "WP" or "WRB" || i == WhPhraseEnd(tokens))
                && (t.Tag == "MD" || t.IsVerb && t.Lemma is "do" or "be" or "have"))
                invertedAux = t;
            else if (invertedAux != null && t != invertedAux && (t.IsVerb || t.Tag is "SC" or "WDT" or "PUNCT")) invertedAux = null;

            if (t.IsFiniteVerb || (t.IsVerb && prev?.Tag is "MD" or "TO" or "NEG")) clauseHasVerb = true;
            if (t.Tag is "SC" or "PUNCT" or "WDT" or "WP" || (t.Tag == "CC" && next != null && StartsClause(tokens, i + 1)))
                clauseHasVerb = false;
            if (t.Tag == "TO") clauseHasVerb = false;
        }
        return tokens;
    }

    private void TagOne(List<TaggedToken> tokens, TaggedToken t, TaggedToken? prev, TaggedToken? next, int i, bool question, bool clauseHasVerb,
        TaggedToken? invertedAux)
    {
        var l = t.Lower;
        t.Lemma = l;

        if (t.Text.Length == 1 && ".,!?;:\"()".Contains(t.Text)) { Set(t, "PUNCT", "punctuation"); return; }
        if (Lexicon.NegationWords.Contains(l)) { Set(t, "NEG", "negation"); t.Lemma = "not"; return; }

        switch (l)
        {
            case "'s":
                if (prev != null && (prev.Tag == "PRP" || prev.Tag is "EX" or "WP" or "WRB") || !NextLooksPossessed(tokens, i))
                    SetVerb(t, "be", "VBZ", "'s=is");
                else
                    Set(t, "POS", "'s=possessive");
                return;
            case "'m": case "'re": SetVerb(t, "be", "VBP", "contraction"); return;
            case "'ve": SetVerb(t, "have", "VBP", "contraction"); return;
            case "'ll": Set(t, "MD", "contraction"); t.Lemma = "will"; return;
            case "'d": Set(t, "MD", "contraction"); t.Lemma = "would"; return;
            case "to":
                if (next != null && Lexicon.VerbForm(next.Text) is { } vf && (vf.Tag is "VBP" || next.Lower == "be") && !Lexicon.Determiners.ContainsKey(next.Lower)
                    && !Lexicon.Pronouns.ContainsKey(next.Lower) && !Lexicon.InNounClass(next.Lower, "place"))
                    Set(t, "TO", "infinitive");
                else
                    Set(t, "IN", "preposition");
                return;
            case "there":
                if (next != null && (Lexicon.BeForms.ContainsKey(next.Lower) || next.Lower == "'s"
                    || (Lexicon.Modals.ContainsKey(next.Lower) && i + 2 < tokens.Count && tokens[i + 2].Lower == "be")))
                    Set(t, "EX", "existential");
                else
                    Set(t, "RB", "place-adverb");
                return;
            case "that":
                if (prev != null && (ComplementTakingPrimes.Contains(prev.Features.GetValueOrDefault("prime", "")) && prev.IsVerb
                    || prev.Lower is "so" or "true" or "sure" or "glad" or "afraid" or "clear" or "possible"))
                    Set(t, "SC", "complementizer");
                // "Dustin claims that John is rich", "it is false that John owns a car", "Anna told Maria that she was tired":
                // a whole clause follows, and what comes before it takes one
                else if (prev != null && (prev.IsVerb && ClauseTakingVerbs.Contains(prev.Lemma) || prev.IsAdjective || prev.IsNominal && ToldSomeone(tokens, i))
                    && ClauseFollows(tokens, i + 1))
                    Set(t, "SC", "complementizer");
                else if (next != null && LooksNounPhraseStart(next))
                    Set(t, "DT", "demonstrative");
                else if (prev != null && prev.IsNoun)
                    Set(t, "WDT", "relative");
                else
                    Set(t, "PRP", "demonstrative-pronoun");
                return;
            case "this": case "these": case "those":
                Set(t, next != null && LooksNounPhraseStart(next) ? "DT" : "PRP", "demonstrative");
                return;
        }

        if (l.Contains('_')) { Set(t, "IN", "multiword-preposition"); return; }

        // "a dog named Rex", "a cat called Felix"
        if (l is "named" or "called" && prev?.IsNoun == true && next != null && char.IsUpper(next.Text[0]))
        {
            SetVerb(t, l == "named" ? "name" : "call", "VBN", "naming-participle");
            return;
        }

        if (Lexicon.WhWords.Contains(l))
        {
            // "Which dog…", "What color…", "How many cats…": a wh-word before a noun is its determiner, and the noun is
            // what the question asks for
            if (question && i == 0 && (l is "what" or "which" && WhDeterminerFollows(tokens, i + 1)
                                       || l == "how" && next?.Lower is "many" or "much" && WhDeterminerFollows(tokens, i + 2)))
            {
                Set(t, "DT", "wh-determiner");
                t.Features["wh"] = l;
            }
            else if (question && (i == 0 || prev?.Tag == "IN"))
                Set(t, l is "where" or "when" or "why" or "how" ? "WRB" : "WP", "wh-question");
            else if (l == "when")
                Set(t, "SC", "when-clause");
            else if (prev != null && (prev.IsNoun || prev.Tag == "PUNCT"))
                Set(t, "WDT", "relative");
            else
                Set(t, "WP", "wh-embedded");
            return;
        }

        if (Lexicon.Subordinators.Contains(l) && prev?.Tag == "DT") { SetNoun(t, "noun-after-determiner"); return; } // "a while"
        if (Lexicon.Subordinators.Contains(l))
        {
            if (ClauseOrPrepositionWords.Contains(l) && !ClauseFollows(tokens, i + 1)) { Set(t, "IN", "temporal-preposition"); return; }
            if (l is "so" or "once" && (next == null || !ClauseFollows(tokens, i + 1))) { Set(t, "RB", "adverb"); return; }
            Set(t, "SC", "subordinator");
            return;
        }

        if (Lexicon.Coordinators.Contains(l)) { Set(t, "CC", "coordinator"); return; }

        if (Lexicon.Modals.ContainsKey(l) && prev?.Tag != "DT") { Set(t, "MD", "modal"); return; }

        if (Lexicon.BeForms.TryGetValue(l, out var beTag)) { SetVerb(t, "be", beTag, "be"); return; }
        if (Lexicon.HaveForms.TryGetValue(l, out var haveTag)) { SetVerb(t, "have", haveTag, "have"); return; }
        if (Lexicon.DoForms.TryGetValue(l, out var doTag)) { SetVerb(t, "do", doTag, "do"); return; }

        if (Lexicon.Numbers.ContainsKey(l) || l.All(char.IsDigit)) { Set(t, "CD", "number"); return; }

        if (Lexicon.Pronouns.TryGetValue(l, out var pronoun))
        {
            if (l == "her") Set(t, next != null && LooksNounPhraseStart(next) && !Lexicon.Pronouns.ContainsKey(next.Lower) ? "PRP$" : "PRP", "her");
            else Set(t, pronoun.Case == "possessive" ? "PRP$" : "PRP", "pronoun");
            t.Lemma = pronoun.Lemma;
            if (pronoun.Deixis != null) t.Features["deixis"] = pronoun.Deixis;
            return;
        }

        if (Lexicon.Determiners.ContainsKey(l))
        {
            if (l == "more" && next != null && (next.Lower == "than" || Lexicon.IsAdjective(next.Text))) { Set(t, "RBR", "more-intensifier"); return; }
            Set(t, "DT", "determiner");
            return;
        }

        if (l == "like")
        {
            // "is like a wolf" / "looks like" → preposition; "Dustin likes" handled by verb forms
            // "Does Dustin like…?", "Rex does not like cats", "Dogs can like cats": do / a modal wants a bare verb
            if (BareVerbAfterSubject(invertedAux, prev) || NearestAuxiliary(tokens, i) is { } aux && (aux.Tag == "MD" || aux.Lemma == "do"))
                SetVerb(t, "like", "VB", "like-verb");
            else if (prev != null && (prev.IsVerb || clauseHasVerb)) Set(t, "IN", "like-preposition");
            else SetVerb(t, "like", "VBP", "like-verb");
            return;
        }

        if (PrepositionAdverbs.Contains(l))
        {
            Set(t, next != null && LooksNounPhraseStart(next) ? "IN" : "RB", "preposition-or-adverb");
            return;
        }
        if (Lexicon.Prepositions.Contains(l) && !(l is "near" or "far" or "close" && Lexicon.IsAdjective(l) && (next == null || !LooksNounPhraseStart(next))))
        {
            Set(t, "IN", "preposition");
            return;
        }

        // Proper nouns: capitalised mid-sentence, or capitalised sentence-initial words the lexicon doesn't know
        var capitalised = char.IsUpper(t.Text[0]);
        // Sentence-initial unknown plural with a plural verb ("Ghosts do not exist", "Wolves are wild") is a common noun;
        // a singular verb ("James runs") keeps it a name.
        if (capitalised && i == 0 && l.EndsWith("s") && !IsKnownLowercaseWord(l) && next != null
            && (next.Lower is "are" or "were" or "do" or "have" or "can" or "will" || Lexicon.VerbForm(next.Text)?.Tag is "VBP" or "VBD"))
        {
            SetNoun(t, "initial-plural");
            return;
        }
        if (capitalised && (i > 0 && !(i == 1 && prev?.Text == "\"") || !IsKnownLowercaseWord(l)))
        {
            Set(t, "NNP", "proper-noun");
            t.Lemma = t.Text;
            return;
        }

        if (Lexicon.TimeAdverbs.ContainsKey(l) || Lexicon.ModalAdverbs.Contains(l) || Lexicon.Intensifiers.Contains(l)
            || Lexicon.OtherAdverbs.Contains(l) && !Lexicon.IsAdjective(l)
            || Lexicon.PlaceAdverbs.ContainsKey(l) && l != "home")
        {
            Set(t, "RB", "adverb");
            return;
        }
        // "came back to Ohio", not "hurt his back"
        if (l == "back" && prev?.IsVerb == true && (next == null || next.Lower == "home" || next.Tag == "PUNCT" || Lexicon.Prepositions.Contains(next.Lower)))
        {
            Set(t, "RB", "adverb");
            return;
        }
        if (l == "home") { Set(t, prev?.IsVerb == true ? "RB" : "NN", "home"); return; }

        if (Lexicon.Comparative(l) is { } comparative && !Lexicon.Adjectives.Contains(l))
        {
            Set(t, comparative.Superlative ? "JJS" : "JJR", "comparative");
            t.Lemma = comparative.Base;
            return;
        }

        var verb = Lexicon.VerbForm(l);
        var adjective = Lexicon.IsAdjective(l)
            // Unknown word with an adjective ending between a determiner/adjective and a noun: "the lazy dog"
            || verb == null && !IsKnownLowercaseWord(l) && prev != null && prev.Tag is "DT" or "JJ" or "PRP$" or "POS"
               && next != null && Lexicon.NounClasses.Values.Any(c => c.Contains(Lexicon.NounLemma(next.Text, out _)))
               && AttributiveSuffixes.Any(l.EndsWith);
        var nounishPrev = prev != null && (prev.Tag is "DT" or "PRP$" or "POS" or "CD" or "IN" || prev.IsAdjective);

        if (adjective && (verb == null || nounishPrev || prev?.Lemma is "be" or "feel" or "seem" or "look" or "become" or "get" or "very" or "so" or "too"))
        {
            if (next?.Lower == "of" && Lexicon.InNounClass(l, "kind")) { SetNoun(t, "kind-of"); return; }
            Set(t, "JJ", "adjective");
            return;
        }

        if (verb != null)
        {
            var (lemma, tag) = verb.Value;
            // "was kicked", "has walked": a past form after be/have/get is the participle
            if (tag == "VBD" && prev?.IsVerb == true && prev.Lemma is "be" or "have" or "get"
                && (!Lexicon.IrregularVerbs.TryGetValue(lemma, out var forms) || forms.Participle == l))
                tag = "VBN";
            var verbContext = prev == null
                || prev.Tag is "PRP" or "NNP" or "NNPS" or "NN" or "NNS" or "MD" or "TO" or "NEG" or "RB" or "WP" or "WDT" or "EX" or "SC"
                || (prev.IsVerb && prev.Lemma is "be" or "have" or "do" && tag is "VBG" or "VBN" or "VBP")
                || (prev.Tag == "CC" && clauseHasVerb == false)
                || (prev.Tag == "CC" && SameTagAsEarlierVerb(tokens, i, tag));
            var nounContext = nounishPrev && !(prev!.Tag == "IN" && tag == "VBG");

            // "Did Rex eat?" / "Can dogs swim?" take the base form; "Is Rex sleeping?" / "Has Rex eaten?" the participle
            if (!nounContext && invertedAux != null && prev != null && (prev.IsNominal || prev.Tag is "NEG" or "RB"))
            {
                if (BareVerbAfterSubject(invertedAux, prev) && tag is "VBP" or "VB")
                {
                    SetVerb(t, lemma, "VB", "question-main-verb");
                    return;
                }
                if (invertedAux.Lemma == "be" && tag is "VBG" or "VBN" || invertedAux.Lemma == "have" && tag is "VBN" or "VBD")
                {
                    SetVerb(t, lemma, invertedAux.Lemma == "have" ? "VBN" : tag, "question-main-verb");
                    return;
                }
            }

            if (!nounContext && verbContext && (!clauseHasVerb || prev?.Tag is "MD" or "TO" or "NEG" or "CC" || prev?.IsVerb == true))
            {
                // Sentence-initial plural followed by a base verb ("Walks help", "Drinks spill") is the subject
                if (tag == "VBZ" && prev == null && next != null && Lexicon.VerbForm(next.Text)?.Tag == "VBP")
                {
                    SetNoun(t, "plural-subject");
                    return;
                }
                if (tag == "VBP" && prev?.Tag == "MD") tag = "VB";
                if (tag == "VBP" && prev?.Tag == "TO") tag = "VB";
                // "Dustin put the book down": were it the present, he puts it
                if (tag == "VBP" && (prev?.Tag is "NNP" or "NN" || prev?.Lower is "he" or "she" or "it") && !(i > 1 && tokens[i - 2].Tag == "CC")
                    && Lexicon.IrregularVerbs.TryGetValue(lemma, out var same) && same.Past == lemma) tag = "VBD";
                SetVerb(t, lemma, tag, "verb");
                return;
            }
            SetNoun(t, "verb-form-as-noun");
            return;
        }

        if (l.Length > 4 && l.EndsWith("ly") && !Lexicon.NounClasses.Values.Any(c => c.Contains(l)))
        {
            Set(t, "RB", "ly-adverb");
            return;
        }

        // Unknown open-class word: verb right after a subject with no verb yet, otherwise noun
        if (!clauseHasVerb && prev != null && prev.Tag is "PRP" or "NNP" or "NNS" or "NN" && !nounishPrev
            && (next == null || !LooksVerbLike(next)))
        {
            var (lemma, tag) = Lexicon.GuessVerb(l);
            SetVerb(t, lemma, tag, "unknown-as-verb");
            return;
        }
        SetNoun(t, "default-noun");
    }

    /// <summary>
    /// A common noun (or adjective + noun) starts at <paramref name="start"/>: "which dog", "what big dogs". A word that is
    /// also a base verb counts when an auxiliary follows it ("What sound does a dog make?").
    /// </summary>
    private static bool WhDeterminerFollows(List<TaggedToken> tokens, int start)
    {
        if (start >= tokens.Count) return false;
        var word = tokens[start];
        var l = word.Lower;
        if (char.IsUpper(word.Text[0]) || Lexicon.WhWords.Contains(l) || Lexicon.Pronouns.ContainsKey(l) || Lexicon.Determiners.ContainsKey(l)
            || Lexicon.Numbers.ContainsKey(l))
            return false;
        if (LooksNounPhraseStart(word)) return true;
        var after = start + 1 < tokens.Count ? tokens[start + 1].Lower : string.Empty;
        return Lexicon.VerbForm(l)?.Tag == "VBP"
               && (Lexicon.BeForms.ContainsKey(after) || Lexicon.DoForms.ContainsKey(after) || Lexicon.HaveForms.ContainsKey(after) || Lexicon.Modals.ContainsKey(after));
    }

    /// <summary>
    /// End (exclusive) of a question's opening wh-phrase, as far as it has been tagged: "What color", "Which big dog",
    /// "How many cats", "What kind of animal", "How big". -1 when the question does not open with one.
    /// </summary>
    public static int WhPhraseEnd(List<TaggedToken> tokens)
    {
        if (tokens.Count < 2) return -1;
        var j = 1;
        // "How big is Rex?": how + adjective asks for a degree
        if (tokens[0].Tag == "WRB" && tokens[0].Lower == "how") return tokens[1].IsAdjective ? 2 : -1;
        if (!tokens[0].Features.ContainsKey("wh") || tokens[0].Tag != "DT") return -1;

        int Noun(int k)
        {
            while (k < tokens.Count && (tokens[k].Tag == "DT" && tokens[k].Lower is "many" or "much" || tokens[k].IsAdjective)) k++;
            var head = k;
            while (k < tokens.Count && tokens[k].Tag is "NN" or "NNS") k++;
            return k == head ? -1 : k;
        }
        j = Noun(j);
        if (j < 0) return -1;
        // "What kind of animal…"
        if (j + 1 < tokens.Count && tokens[j].Lower == "of" && Lexicon.InNounClass(tokens[j - 1].Lemma, "kind") && Noun(j + 1) is > 0 and var end) j = end;
        return j;
    }

    /// <summary>An inverted do / modal ("Does Dustin like…", "Can dogs swim") wants a bare verb once its subject has been read.</summary>
    private static bool BareVerbAfterSubject(TaggedToken? invertedAux, TaggedToken? prev) =>
        invertedAux != null && prev != null && (invertedAux.Tag == "MD" || invertedAux.Lemma == "do")
        && (prev.IsNominal || prev.Tag is "NEG" or "RB");

    /// <summary>The auxiliary or verb right before position i, skipping negation and adverbs ("does not", "can really").</summary>
    private static TaggedToken? NearestAuxiliary(List<TaggedToken> tokens, int i)
    {
        var j = i - 1;
        while (j >= 0 && tokens[j].Tag is "NEG" or "RB") j--;
        return j >= 0 && (tokens[j].Tag == "MD" || tokens[j].IsVerb) ? tokens[j] : null;
    }

    private static bool IsKnownLowercaseWord(string l) =>
        Lexicon.Pronouns.ContainsKey(l) || Lexicon.Determiners.ContainsKey(l) || Lexicon.Prepositions.Contains(l)
        || Lexicon.Subordinators.Contains(l) || Lexicon.Coordinators.Contains(l) || Lexicon.WhWords.Contains(l)
        || Lexicon.Modals.ContainsKey(l) || Lexicon.NegationWords.Contains(l) || Lexicon.Numbers.ContainsKey(l)
        || Lexicon.VerbForm(l) != null || Lexicon.IsAdjective(l) || Lexicon.TimeAdverbs.ContainsKey(l)
        || Lexicon.ModalAdverbs.Contains(l) || Lexicon.OtherAdverbs.Contains(l) || Lexicon.PlaceAdverbs.ContainsKey(l)
        || Lexicon.Intensifiers.Contains(l) || l is "there" or "to" or "like"
        || Lexicon.NounClasses.Values.Any(c => c.Contains(Lexicon.NounLemma(l, out _)));

    private static bool LooksNounPhraseStart(TaggedToken t)
    {
        var l = t.Lower;
        if (Lexicon.Determiners.ContainsKey(l) || Lexicon.Numbers.ContainsKey(l) || Lexicon.IsAdjective(l)) return true;
        if (Lexicon.Pronouns.TryGetValue(l, out var p)) return p.Case == "possessive";
        if (char.IsUpper(t.Text[0])) return true;
        if (Lexicon.Prepositions.Contains(l) || Lexicon.Subordinators.Contains(l) || Lexicon.Coordinators.Contains(l)
            || Lexicon.Modals.ContainsKey(l) || Lexicon.NegationWords.Contains(l) || Lexicon.BeForms.ContainsKey(l)
            || Lexicon.HaveForms.ContainsKey(l) || Lexicon.DoForms.ContainsKey(l) || l.Length == 1 && !char.IsLetterOrDigit(l[0])
            || Lexicon.TimeAdverbs.ContainsKey(l) || Lexicon.OtherAdverbs.Contains(l) || l.EndsWith("ly"))
            return false;
        var verb = Lexicon.VerbForm(l);
        return verb == null || verb.Value.Tag == "VBP" && Lexicon.NounClasses.Values.Any(c => c.Contains(l));
    }

    private static bool LooksVerbLike(TaggedToken t) => Lexicon.VerbForm(t.Text) != null && !LooksNounPhraseStart(t);

    /// <summary>Possessive 's is followed by the possessed noun phrase (Dustin's [brown] dog).</summary>
    private static bool NextLooksPossessed(List<TaggedToken> tokens, int i)
    {
        if (i + 1 >= tokens.Count) return false;
        var next = tokens[i + 1];
        var l = next.Lower;
        if (Lexicon.Determiners.ContainsKey(l) && l is not ("own")) return false;
        if (Lexicon.NegationWords.Contains(l) || Lexicon.Prepositions.Contains(l) || l.EndsWith("ing") || l.EndsWith("ly")
            || Lexicon.TimeAdverbs.ContainsKey(l) || Lexicon.Intensifiers.Contains(l) || l.Length == 1 && !char.IsLetterOrDigit(l[0]))
            return false;
        if (Lexicon.IsAdjective(l))
        {
            // Dustin's big dog (possessive) vs Dustin's big. (is)
            return i + 2 < tokens.Count && char.IsLetter(tokens[i + 2].Text[0]) && !Lexicon.Prepositions.Contains(tokens[i + 2].Lower)
                && !Lexicon.Coordinators.Contains(tokens[i + 2].Lower);
        }
        var verb = Lexicon.VerbForm(l);
        return verb == null || verb.Value.Tag == "VBP";
    }

    /// <summary>True when the words from <paramref name="start"/> up to the next boundary contain a subject + verb.</summary>
    private static bool ClauseFollows(List<TaggedToken> tokens, int start)
    {
        var sawNominal = false;
        for (var j = start; j < tokens.Count; j++)
        {
            var l = tokens[j].Lower;
            if (l.Length == 1 && ".,!?;:".Contains(l)) return false;
            if (Lexicon.Pronouns.TryGetValue(l, out var p) && p.Case is "subject" or "object") { sawNominal = true; continue; }
            if (sawNominal && (Lexicon.BeForms.ContainsKey(l) || Lexicon.HaveForms.ContainsKey(l) || Lexicon.DoForms.ContainsKey(l)
                || Lexicon.Modals.ContainsKey(l) || l == "'s"))
                return true;
            var verb = Lexicon.VerbForm(l);
            var previous = j > start ? tokens[j - 1].Lower : null;
            var afterModifier = previous != null && (Lexicon.Determiners.ContainsKey(previous) || Lexicon.IsAdjective(previous));
            if (sawNominal && verb != null && !afterModifier && !Lexicon.IsAdjective(l)
                && (verb.Value.Tag is "VBZ" or "VBD" || verb.Value.Tag == "VBP" && j > start))
                return true;
            if (verb == null || Lexicon.Determiners.ContainsKey(l) || char.IsUpper(tokens[j].Text[0])) sawNominal = true;
        }
        return false;
    }

    /// <summary>
    /// The noun before position i is who something is said to ("told Maria", "told the man", "told him"): a speech verb
    /// comes right before that noun phrase, and the noun is a person. "Told the story that Anna wrote" is not this.
    /// </summary>
    private static bool ToldSomeone(List<TaggedToken> tokens, int i)
    {
        var head = tokens[i - 1];
        if (head.Tag is not ("PRP" or "NNP") && !Lexicon.InNounClass(head.Lemma, "person")) return false;
        var j = i - 2;
        while (j >= 0 && (tokens[j].Tag is "DT" or "PRP$" or "POS" or "CD" or "NNP" || tokens[j].IsAdjective)) j--;
        return j >= 0 && tokens[j].IsVerb && tokens[j].Features.GetValueOrDefault("prime") == "SAY";
    }

    private static bool StartsClause(List<TaggedToken> tokens, int start) => ClauseFollows(tokens, start);

    private static bool SameTagAsEarlierVerb(List<TaggedToken> tokens, int i, string tag)
    {
        for (var j = i - 1; j >= 0; j--)
        {
            if (tokens[j].Tag is "SC" or "PUNCT") return false;
            if (tokens[j].IsFiniteVerb) return tokens[j].Tag == tag || tag == "VBP" && tokens[j].Tag == "VBP";
        }
        return false;
    }

    private static void Set(TaggedToken t, string tag, string rule)
    {
        t.Tag = tag;
        t.Features["rule"] = rule;
    }

    private static void SetVerb(TaggedToken t, string lemma, string tag, string rule)
    {
        Set(t, tag, rule);
        t.Lemma = lemma;
        t.Features["prime"] = Lexicon.VerbPrime(lemma);
    }

    private static void SetNoun(TaggedToken t, string rule)
    {
        t.Lemma = Lexicon.NounLemma(t.Text, out var plural);
        Set(t, plural ? "NNS" : "NN", rule);
        if (plural) t.Features["plural"] = "true";
    }
}

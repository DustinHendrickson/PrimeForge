namespace PrimeForge;

/// <summary>
/// Maps a dependency syntax tree to the RG Tree: verbs (tense / aspect / voice / negation / modal / prime),
/// subjects, objects, complements, modifiers, prepositional phrases, time expressions and nested clauses.
/// Passive clauses are normalised to active roles (the by-agent becomes the subject).
/// </summary>
public class RgTreeBuilder : IRgTreeBuilder
{
    public RgTreeDto Build(SyntaxTreeNode syntaxTree)
    {
        var sentenceId = syntaxTree.Feature("sentenceId");
        if (sentenceId.Length == 0) sentenceId = $"sent{(int.TryParse(syntaxTree.Feature("sentenceIndex"), out var index) ? index + 1 : 1)}";

        var tree = BuildClause(syntaxTree, sentenceId);
        tree.Text = syntaxTree.Feature("text");
        tree.Mood = syntaxTree.Feature("mood") is { Length: > 0 } mood ? mood : "declarative";
        var wh = syntaxTree.Feature("wh");
        tree.WhWord = wh.Length > 0 ? wh : null;
        tree.Earlier = syntaxTree.Feature("earlier") == "true";
        tree.Change = syntaxTree.Feature("change") is { Length: > 0 } change ? change : null;
        return tree;
    }

    private RgTreeDto BuildClause(SyntaxTreeNode node, string sentenceId)
    {
        var tree = new RgTreeDto { SentenceId = sentenceId, Relation = node.DepRole is "root" or "" ? "root" : node.DepRole };
        var mark = node.ChildrenWith("mark", "cc").FirstOrDefault();
        if (mark != null) tree.Marker = mark.Lemma.Length > 0 ? mark.Lemma : mark.Label.ToLowerInvariant();

        if (node.Features.ContainsKey("fragment"))
        {
            if (node.PosTag.StartsWith("NN") || node.PosTag is "PRP" or "CD" or "DT") tree.Subjects.AddRange(Nouns<RgNoun>(node, sentenceId, tree));
            return tree;
        }

        var verb = new RgVerb
        {
            Text = node.Label,
            Lemma = node.Lemma,
            Tense = node.Feature("tense"),
            Aspect = node.Feature("aspect"),
            Voice = node.Feature("voice"),
            Negated = node.Feature("negated") == "true",
            Modal = NullIfEmpty(node.Feature("modal")),
            ModalPrime = NullIfEmpty(node.Feature("modalPrime")),
            Prime = node.Feature("prime")
        };
        verb.Ceased = verb.Negated && node.Children.Any(c => c.DepRole == "neg" && c.Label.Equals("no_longer", StringComparison.OrdinalIgnoreCase)
            || c.Label.Equals("anymore", StringComparison.OrdinalIgnoreCase));
        tree.Verbs.Add(verb);
        tree.Existential = node.Feature("existential") == "true";
        tree.DirectSpeech = node.Feature("directSpeech") == "true";
        var passive = verb.Voice == "passive";

        foreach (var child in node.Children)
        {
            switch (child.DepRole)
            {
                case "nsubj":
                    tree.Subjects.AddRange(Nouns<RgNoun>(child, sentenceId, tree));
                    break;
                case "nsubjpass":
                    tree.DirectObjects.AddRange(Nouns<RgDirectObject>(child, sentenceId, tree));
                    break;
                case "agent":
                    foreach (var pobj in child.ChildrenWith("pobj")) tree.Subjects.AddRange(Nouns<RgNoun>(pobj, sentenceId, tree));
                    break;
                case "dobj":
                    if (passive) tree.Complements.AddRange(Nouns<RgComplement>(child, sentenceId, tree));
                    else tree.DirectObjects.AddRange(Nouns<RgDirectObject>(child, sentenceId, tree));
                    break;
                case "iobj":
                    tree.IndirectObjects.AddRange(Nouns<RgNoun>(child, sentenceId, tree));
                    break;
                case "attr":
                    tree.Complements.AddRange(Nouns<RgComplement>(child, sentenceId, tree));
                    break;
                case "acomp":
                    tree.Complements.AddRange(AdjectiveComplements(child, sentenceId, tree));
                    break;
                case "prep":
                    tree.Prepositions.AddRange(Prepositions(child, "verb", sentenceId, tree));
                    break;
                case "advmod":
                    var modifier = Adverb(child);
                    verb.VerbModifiers.Add(modifier);
                    tree.Modifiers.Add(modifier);
                    break;
                case "npadvmod" when child.PosTag == "TIME":
                    tree.Times.Add(new RgTime { Text = child.Label, Key = child.Feature("time"), Relation = child.Feature("timeRelation") });
                    break;
                case "npadvmod":
                    tree.DirectObjects.AddRange(Nouns<RgDirectObject>(child, sentenceId, tree));
                    break;
                case "neg":
                    verb.Negated = true;
                    break;
                case "advcl" or "ccomp" or "xcomp" or "conj":
                    tree.Clauses.Add(Clause(child, sentenceId));
                    break;
            }
        }
        // "Dustin told Maria that John is tired": Maria is who was told; what was said is the clause
        if (verb.Prime == "SAY" && tree.IndirectObjects.Count == 0 && tree.DirectObjects.Count == 1 && tree.Clauses.Any(c => c.Relation == "ccomp")
            && tree.DirectObjects[0] is var told && (told.IsProperNoun || told.IsPronoun || Lexicon.InNounClass(told.Lemma, "person")))
        {
            tree.DirectObjects.Clear();
            tree.IndirectObjects.Add(told);
        }
        return tree;
    }

    private RgClause Clause(SyntaxTreeNode child, string sentenceId, string? attachedTo = null)
    {
        var clauseTree = BuildClause(child, sentenceId);
        return new RgClause { Relation = child.DepRole, Marker = clauseTree.Marker, Tree = clauseTree, AttachedToNodeId = attachedTo };
    }

    /// <summary>A noun node plus its coordinated conjuncts (Dustin and Sundance → two nouns).</summary>
    private IEnumerable<T> Nouns<T>(SyntaxTreeNode node, string sentenceId, RgTreeDto clause) where T : RgNoun, new()
    {
        yield return Noun<T>(node, sentenceId, clause);
        foreach (var conj in node.ChildrenWith("conj").Where(c => !c.PosTag.StartsWith("VB")))
            yield return Noun<T>(conj, sentenceId, clause);
    }

    private T Noun<T>(SyntaxTreeNode node, string sentenceId, RgTreeDto clause) where T : RgNoun, new()
    {
        var noun = new T
        {
            NodeId = node.NodeId,
            Text = node.Label,
            Lemma = node.Lemma,
            Number = node.Feature("number") is { Length: > 0 } number ? number : "singular",
            IsProperNoun = node.Feature("proper") == "true",
            IsPronoun = node.Feature("pronoun") == "true",
            Person = int.TryParse(node.Feature("person"), out var person) ? person : 3,
            Deixis = NullIfEmpty(node.Feature("deixis")),
            PrimeConcept = NullIfEmpty(node.Feature("primeConcept")),
            WhWord = NullIfEmpty(node.Feature("wh")),
            Quantifier = NullIfEmpty(node.Feature("quantifier")),
            Negative = node.Feature("negative") == "true",
            Definite = node.Feature("definite") == "true",
            Inherited = node.Feature("inherited") == "true",
            Headless = node.Feature("adjectiveHead") == "true" || node.PosTag == "DT",
            Partitive = node.Feature("partitive") == "true",
            Gender = NullIfEmpty(node.Feature("gender"))
        };
        if (node.PosTag == "CD") noun.Count = node.Label.ToLowerInvariant();

        foreach (var child in node.Children)
        {
            switch (child.DepRole)
            {
                case "det":
                    noun.Determiner ??= child.Lemma;
                    if (child.Feature("demonstrative") == "true") noun.Demonstrative = true;
                    break;
                case "amod":
                    noun.Modifiers.Add(new RgModifier
                    {
                        Text = child.Label, Lemma = child.Lemma, Type = "adjective", Degree = NullIfEmpty(child.Feature("degree")),
                        Intensifiers = child.ChildrenWith("advmod").Select(a => a.Lemma).ToList()
                    });
                    break;
                case "poss":
                    noun.Possessor = Noun<RgNoun>(child, sentenceId, clause);
                    break;
                case "prep":
                    noun.Prepositions.AddRange(Prepositions(child, "noun", sentenceId, clause));
                    break;
                case "relcl":
                    clause.Clauses.Add(Clause(child, sentenceId, node.NodeId));
                    break;
                case "nummod":
                    noun.Count ??= child.Label.ToLowerInvariant();
                    break;
                case "appos":
                    noun.Appositive = Noun<RgNoun>(child, sentenceId, clause);
                    noun.Gender ??= noun.Appositive.Gender;
                    break;
                case "compound":
                    noun.Modifiers.Add(new RgModifier { Text = child.Label, Lemma = child.Lemma, Type = "compound" });
                    break;
            }
        }
        return noun;
    }

    private IEnumerable<RgComplement> AdjectiveComplements(SyntaxTreeNode node, string sentenceId, RgTreeDto clause)
    {
        foreach (var adjective in new[] { node }.Concat(node.ChildrenWith("conj")))
        {
            var complement = new RgComplement
            {
                NodeId = adjective.NodeId,
                Text = adjective.Label,
                Lemma = adjective.Lemma,
                IsAdjective = true,
                WhWord = NullIfEmpty(adjective.Feature("wh")),
                Degree = NullIfEmpty(adjective.Feature("degree")),
                Intensifiers = adjective.ChildrenWith("advmod").Select(a => a.Lemma).ToList()
            };
            var than = node.ChildrenWith("prep").FirstOrDefault(p => p.Lemma == "than")?.ChildWith("pobj");
            if (than != null) complement.Than = Noun<RgNoun>(than, sentenceId, clause);
            yield return complement;
        }
    }

    private IEnumerable<RgPreposition> Prepositions(SyntaxTreeNode prep, string attachedTo, string sentenceId, RgTreeDto clause)
    {
        var objects = prep.ChildrenWith("pobj").ToList();
        if (objects.Count == 0)
        {
            yield return new RgPreposition { Preposition = prep.Lemma, AttachedTo = attachedTo };
            yield break;
        }
        foreach (var pobj in objects)
        {
            foreach (var noun in Nouns<RgNoun>(pobj, sentenceId, clause))
                yield return new RgPreposition { Preposition = prep.Lemma, Object = noun, AttachedTo = attachedTo };
        }
    }

    private static RgModifier Adverb(SyntaxTreeNode node) => new()
    {
        Text = node.Label,
        Lemma = node.Lemma,
        Type = node.Feature("adverbType") is { Length: > 0 } type ? type : "adverb"
    };

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}

namespace PrimeForge;

/// <summary>
/// "Dustin saw the man with the telescope": grammar allows the phrase to go with the seeing or with the man. The parser
/// hangs it on the verb; this decides, by the rules below, whether it belongs there, belongs to a noun, or cannot be told.
///   - "put", "keep", "leave" ...: the phrase says where the thing ends up, so it stays with the verb;
///   - "has a dog with brown hair": having uses no tool and happens at no place, so it describes the dog;
///   - "is a dog with brown hair": the same;
///   - "cut the bread with a knife": the verb's molecule names a tool, so it is the tool;
///   - "saw Maria with the telescope": a name or pronoun is not narrowed down by a phrase, so it stays with the verb;
///   - otherwise it is open.
/// </summary>
public static class Attachments
{
    private static readonly HashSet<string> Places = new(StringComparer.OrdinalIgnoreCase)
    {
        "in", "inside", "on", "under", "below", "beneath", "underneath", "above", "near", "beside", "behind", "next to", "in front of", "on top of"
    };

    public static void Apply(RgTreeDto tree, IReadOnlyList<PrimeMolecule> molecules, ReadingPass? pass)
    {
        if (tree.Mood != "imperative") Clause(tree, molecules, pass);
        foreach (var clause in tree.Clauses) Apply(clause.Tree, molecules, pass);
    }

    private static void Clause(RgTreeDto tree, IReadOnlyList<PrimeMolecule> molecules, ReadingPass? pass)
    {
        if (tree.Verbs.FirstOrDefault() is not { } verb) return;
        var earlier = new List<RgNoun>();
        foreach (var prep in tree.Prepositions.ToList())
        {
            var with = prep.Preposition == "with";
            if (prep.Object == null || !with && !Places.Contains(prep.Preposition)) continue;
            RgNoun? target = verb.Lemma == "be" ? tree.Complements.LastOrDefault(c => !c.IsAdjective) : tree.DirectObjects.LastOrDefault();
            if (target == null || verb.Lemma == "be" && !with) continue;

            var phrase = $"{prep.Preposition} {Words(prep.Object)}";
            if (verb.Lemma == "be" || verb.Prime == "HAVE")
            {
                if (Describable(target)) Move(tree, prep, target);
                continue;
            }
            var nouns = new[] { target }.Concat(earlier).Where(Describable).ToList();
            var toolVerb = with && molecules.Any(m => m.Verbs.Contains(verb.Lemma, StringComparer.OrdinalIgnoreCase)
                && m.Components.Any(c => c.From == "pobj:with" || c.To == "pobj:with"));
            var rule = !with && Lexicon.PlacementVerbs.Contains(verb.Lemma) ? $"“{verb.Lemma}” says where the thing goes"
                : toolVerb ? $"“{verb.Lemma}” takes a tool"
                : null;
            if (!with) earlier.Add(prep.Object);
            if (nouns.Count == 0) continue;

            const string onVerb = "verb";
            var choice = new Choice
            {
                Id = $"attach:{prep.Object.NodeId}", Kind = ChoiceKinds.Attachment, Words = phrase, Chosen = onVerb,
                Status = rule == null ? ChoiceStatuses.Open : ChoiceStatuses.Rule,
                Rule = rule ?? "a phrase after the object goes with the verb first",
                Options = new[] { new ChoiceOption { Id = onVerb, Text = $"{verb.Text} {phrase}" } }
                    .Concat(nouns.Select(n => new ChoiceOption { Id = n.NodeId, Text = $"{Words(n)} {phrase}" })).ToList()
            };
            if (rule == null && pass?.Selection.GetValueOrDefault(choice.Id) is { } selected)
            {
                choice.Chosen = selected;
                if (nouns.FirstOrDefault(n => n.NodeId == selected) is { } head) Move(tree, prep, head);
            }
            pass?.Choices.Add(choice);
        }
    }

    /// <summary>A phrase can say which one is meant, but not of a name or a pronoun.</summary>
    private static bool Describable(RgNoun noun) => !noun.IsProperNoun && !noun.IsPronoun && noun.PrimeConcept == null && noun.WhWord == null;

    private static void Move(RgTreeDto tree, RgPreposition prep, RgNoun head)
    {
        tree.Prepositions.Remove(prep);
        prep.AttachedTo = "noun";
        head.Prepositions.Add(prep);
    }

    private static string Words(RgNoun noun)
    {
        var owner = noun.Possessor == null ? noun.Determiner : noun.Possessor.IsPronoun ? noun.Possessor.Text.ToLowerInvariant() : $"{noun.Possessor.Text}'s";
        return string.Join(" ", new[] { owner }.Concat(noun.Modifiers.Where(m => m.Type == "adjective").Select(m => m.Text)).Append(noun.Text)
            .Where(w => !string.IsNullOrEmpty(w)));
    }
}

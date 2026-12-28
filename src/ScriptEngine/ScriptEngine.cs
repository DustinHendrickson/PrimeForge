namespace PrimeForge;

/// <summary>
/// Evaluates Prime Scripts against an RG Tree, clause by clause, in a fixed order:
///   1. resolve every noun to a graph node (ReferentResolver);
///   2. evaluate each script's conditions (remembering what matched) and drop overridden scripts;
///   3. register operators (NOT, MAYBE, CAN, IF, THINK, SAY, WANT, VERY, quantifiers) and story primes;
///   4. emit instance typing for new referents (dog#d.1 IS dog);
///   5. evaluate nested clauses, passing operators down (THINK wraps its complement, IF wraps both halves);
///   6. run relation / descriptor actions, wrapping each relation in the operators in force: THINK(NOT(IS));
///   7. build the clause's StoryInstance with role edges; 8. expand prime molecules for the verb.
/// Triples are deduplicated per sentence; every triple's provenance names the script and action that produced it.
/// </summary>
public class ScriptEngine : IScriptEngine
{
    private readonly IClock _clock;
    private readonly IPrimeScriptRepository _scriptRepository;

    /// <summary>Read per sentence: a person can add molecules while PrimeForge runs.</summary>
    private IReadOnlyList<PrimeMolecule> _molecules => _scriptRepository.GetAllMolecules();

    public ScriptEngine(IClock clock, IPrimeScriptRepository scriptRepository)
    {
        _clock = clock;
        _scriptRepository = scriptRepository;
    }

    public void Evaluate(RgTreeDto rgTree, List<PrimeScript> scripts, SemanticResult result) =>
        Evaluate(rgTree, scripts, result, new DiscourseContext(rgTree.SentenceId.Length > 0 ? rgTree.SentenceId : "d"));

    public void Evaluate(RgTreeDto rgTree, List<PrimeScript> scripts, SemanticResult result, DiscourseContext discourse)
    {
        new SentenceRun(this, rgTree, scripts, result, discourse).Run();
    }

    // ======================================================================================

    /// <param name="Phrase">The noun an attributive adjective sits in ("the big dog"); null for a predicate adjective ("is big").</param>
    private sealed record AdjectiveRef(string Lemma, string Text, List<string> Intensifiers, string? Degree, List<RgNoun> Owners, RgNoun? Than, string? Wh = null,
        RgNoun? Phrase = null);

    private sealed record RefNode(string Id, string Name, EdgeScope Scope, RgNoun? Noun = null, AdjectiveRef? Adjective = null, string? Prep = null);

    private sealed class Match
    {
        public PrimeScript Script = null!;
        public List<RgNoun> Nouns = new();
        public List<AdjectiveRef> Adjectives = new();
        public List<RgPreposition> Preps = new();
        public List<RgClause> Clauses = new();
        public List<RgTime> Times = new();
        public HashSet<string> Intensifiers = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class Clause
    {
        public RgTreeDto Tree = null!;
        public StoryInstance Story = null!;
        public string Mood = "declarative";
        public ClauseReading Reading = new();
        public Dictionary<RgNoun, ResolvedNode> Resolved = new(ReferenceEqualityComparer.Instance);
        public List<(RgNoun Noun, NounSlot Slot, string Role)> Nouns = new();
        public List<AdjectiveRef> Adjectives = new();
        public List<string> Inherited = new();
        public List<string> SelfOperators = new();
        public List<string> ContentOperators = new();
        public Dictionary<string, List<string>> MarkerOperators = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> IntensifierOperators = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> FromOperators = new(StringComparer.Ordinal);
        public List<(RgClause Clause, StoryInstance Story)> Children = new();

        /// <summary>When the clause says its own states hold: null in the plain present.</summary>
        public FactTime? When;

        /// <summary>Appositive description → the named noun it describes.</summary>
        public Dictionary<RgNoun, RgNoun> AppositiveHeads = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// The operators in force, outermost first. A negation inherited from the clause above meets this clause's own
        /// ("It is not true that John does not own a car"): two denials of one claim cancel, so neither is written.
        /// (Two marks inside one clause, "nobody ... not", stay one negation.)
        /// </summary>
        public IEnumerable<string> ClauseOperators
        {
            get
            {
                var self = SelfOperators.ToList();
                if (Inherited.Count == 0 || Inherited[^1] != "NOT") return Inherited.Concat(self);
                var own = self.TakeWhile(o => o is "QUESTION" or "NOT").ToList();
                return own.Contains("NOT") ? Inherited.SkipLast(1).Concat(self.Where(o => o != "NOT")) : Inherited.Concat(self);
            }
        }
    }

    private sealed class SentenceRun
    {
        private static readonly Dictionary<string, string> PrepositionRoles = new(StringComparer.OrdinalIgnoreCase)
        {
            ["to"] = "TARGET", ["into"] = "TARGET", ["onto"] = "TARGET", ["toward"] = "TARGET", ["towards"] = "TARGET",
            ["from"] = "SOURCE", ["out of"] = "SOURCE", ["with"] = "INSTRUMENT", ["about"] = "TOPIC", ["for"] = "BENEFICIARY"
        };

        private readonly ScriptEngine _engine;
        private readonly RgTreeDto _root;
        private readonly List<PrimeScript> _scripts;
        private readonly SemanticResult _result;
        private readonly DiscourseContext _discourse;
        private readonly ReferentResolver _resolver;
        private readonly Dictionary<string, TripleFact> _emitted = new(StringComparer.Ordinal);

        /// <summary>Operator prime → the scripts that registered it in this sentence (recorded on every wrapped triple).</summary>
        private readonly Dictionary<string, SortedSet<string>> _operatorScripts = new(StringComparer.Ordinal);

        private int _storyCounter;

        public SentenceRun(ScriptEngine engine, RgTreeDto root, List<PrimeScript> scripts, SemanticResult result, DiscourseContext discourse)
        {
            _engine = engine;
            _root = root;
            _scripts = scripts;
            _result = result;
            _discourse = discourse;
            _resolver = new ReferentResolver(discourse, root.SentenceId);
        }

        private string SentenceId => _root.SentenceId;

        public void Run()
        {
            var story = EvaluateClause(_root, new List<string>(), parent: null, mood: _root.Mood);
            _result.Story = story;
            _result.Stories.Remove(story);
            _result.Stories.Insert(0, story);
        }

        private StoryInstance EvaluateClause(RgTreeDto tree, List<string> inherited, StoryInstance? parent, string mood)
        {
            var verb = tree.Verbs.FirstOrDefault();
            var storyId = parent == null ? $"story:{SentenceId}" : $"story:{SentenceId}.{++_storyCounter}";
            var clause = new Clause
            {
                Tree = tree,
                Mood = mood,
                Inherited = inherited,
                Story = new StoryInstance
                {
                    InstanceId = storyId,
                    Event = verb?.Lemma ?? string.Empty,
                    Prime = verb?.Prime ?? string.Empty,
                    Mood = mood,
                    ParentInstanceId = parent?.InstanceId,
                    Relation = tree.Relation,
                    Marker = tree.Marker,
                    Tense = tree.Relation == "xcomp" && parent != null ? parent.Tense : verb?.Tense ?? "present"
                },
                Reading = new ClauseReading
                {
                    IsBe = verb?.Lemma == "be",
                    VerbLemma = verb?.Lemma ?? string.Empty,
                    Tense = verb?.Tense ?? "present",
                    Aspect = verb?.Aspect ?? "simple",
                    ComplementVerbLemma = tree.Clauses.FirstOrDefault(c => c.Relation == "xcomp")?.Tree.Verbs.FirstOrDefault()?.Lemma ?? string.Empty
                }
            };
            var subject = tree.Subjects.FirstOrDefault();
            clause.Reading.Generic = verb != null && clause.Reading.Tense == "present" && clause.Reading.Aspect == "simple"
                && subject != null && ReferentResolver.IsGenericSubject(subject) && mood != "imperative";
            _result.Stories.Add(clause.Story);
            clause.When = ClauseTime(clause);

            // 1. Resolve nouns (subjects first so pronouns in objects can find them)
            CollectNouns(clause);
            foreach (var prep in tree.Prepositions.Concat(clause.Nouns.SelectMany(n => n.Noun.Prepositions)))
            {
                if (prep.Object != null && (prep.Preposition is "in" or "at" or "inside" or "into" || prep.Preposition is "to" or "from" && verb?.Prime == "MOVE"))
                    clause.Reading.PlaceNouns.Add(prep.Object.NodeId);
            }
            foreach (var (noun, slot, _) in clause.Nouns)
            {
                var resolved = clause.Resolved[noun] = _resolver.Resolve(noun, slot, clause.Reading);
                if (noun.IsPronoun || resolved.Resolution.StartsWith("pronoun", StringComparison.Ordinal))
                    _result.Pronouns.Add(new PronounResolution(noun.Text, resolved.Id, resolved.Name, resolved.Resolution));
            }
            CollectAdjectives(clause);

            // 2. Conditions and overrides
            var matches = new List<Match>();
            foreach (var script in _scripts)
            {
                var match = new Match { Script = script };
                if (script.Conditions.Count > 0 && script.Conditions.All(c => ConditionHolds(c, clause, match) != c.Negate))
                    matches.Add(match);
            }
            var overridden = matches.SelectMany(m => m.Script.Overrides).ToHashSet(StringComparer.Ordinal);
            matches.RemoveAll(m => overridden.Contains(m.Script.ScriptId));

            // 3. Operators and story primes
            foreach (var match in matches)
            {
                foreach (var action in match.Script.Actions)
                {
                    if (action.SetStoryPrime != null) clause.Story.Prime = action.SetStoryPrime;
                    if (action.Operator != null) RegisterOperator(clause, match, action);
                }
            }
            clause.Story.Operators = clause.ClauseOperators.Distinct().ToList();

            // 4. Instance typing for referents introduced in this clause
            foreach (var referent in _resolver.NewReferents.ToList())
            {
                Emit(clause, "IS", new RefNode(referent.Id, referent.Name, EdgeScope.Instance),
                    new RefNode(SemanticNode.BuildId(referent.Lemma), referent.Lemma, EdgeScope.Typical),
                    "referent", "BE_SOMEONE_SOMETHING", 0, wrappers: Array.Empty<string>(), referent.Noun?.NodeId,
                    new Dictionary<string, string> { ["resolution"] = referent.Resolution });
            }
            _resolver.NewReferents.Clear();

            // 5. Nested clauses
            foreach (var child in tree.Clauses)
            {
                var childInherited = new List<string>(inherited);
                switch (child.Relation)
                {
                    case "conj":
                        childInherited.AddRange(ConjunctOperators(clause.SelfOperators, child.Tree));
                        break;
                    case "ccomp" or "xcomp":
                        childInherited.AddRange(clause.ContentOperators);
                        break;
                }
                if (child.Marker != null && clause.MarkerOperators.TryGetValue(child.Marker, out var markerOps)) childInherited.AddRange(markerOps);

                // Direct speech: inside the quote, "I" is whoever is quoted
                var (speakerId, speakerName) = (_discourse.SpeakerId, _discourse.SpeakerName);
                var quoted = child.Tree.DirectSpeech ? tree.Subjects.Select(s => clause.Resolved.GetValueOrDefault(s)).FirstOrDefault(r => r != null) : null;
                if (quoted != null) (_discourse.SpeakerId, _discourse.SpeakerName) = (quoted.Id, quoted.Name);
                var childStory = EvaluateClause(child.Tree, childInherited.Distinct().ToList(), clause.Story, mood);
                (_discourse.SpeakerId, _discourse.SpeakerName) = (speakerId, speakerName);
                clause.Children.Add((child, childStory));
            }

            // 6. Relations and descriptors
            foreach (var match in matches.OrderBy(m => m.Script.Phase))
            {
                for (var a = 0; a < match.Script.Actions.Count; a++)
                {
                    var action = match.Script.Actions[a];
                    if (action.CreateRelation != null) RunRelation(clause, match, action, a);
                    if (action.CreateDescriptor != null) RunDescriptor(clause, match, action, a);
                }
            }

            // 7. Story instance
            if (verb != null) BuildStory(clause);

            // 8. Prime molecules
            if (verb != null)
            {
                foreach (var molecule in _engine._molecules.Where(m => m.Verbs.Contains(verb.Lemma, StringComparer.OrdinalIgnoreCase)))
                {
                    var moleculeMatch = new Match { Script = new PrimeScript { ScriptId = $"molecule:{molecule.Name}" } };
                    foreach (var component in molecule.Components)
                    {
                        if (component.Time != null)
                        {
                            EmitChange(clause, molecule, component, moleculeMatch);
                            continue;
                        }
                        foreach (var from in ResolveRef(component.From, clause, moleculeMatch))
                        foreach (var to in ResolveRef(component.To, clause, moleculeMatch))
                        {
                            var wrappers = IsStory(from) || from.Noun == null && to.Noun == null && !IsStory(to) ? new List<string>() : clause.ClauseOperators.ToList();
                            Emit(clause, Compose(wrappers, component.Relation), from, to, $"molecule:{molecule.Name}", molecule.Name, 0,
                                wrappers, from.Noun?.NodeId);
                        }
                    }
                }
            }

            return clause.Story;
        }

        // ------------------------------------------------------------------ time

        private FactTime? ClauseTime(Clause clause)
        {
            var time = clause.Tree.Times.FirstOrDefault(t => t.Relation is "before" or "after" or "now" && t.Key != "now");
            var relation = clause.Tree.Verbs.FirstOrDefault()?.Ceased == true && clause.Story.Tense == "present" ? FactTime.Since
                : clause.Story.Tense switch { "past" => FactTime.Past, "future" => FactTime.Future, _ => null };
            if (relation == null) return null;
            // "He no longer owns it today" does not say the change was today
            return relation == FactTime.Since ? new FactTime { Relation = relation, EventId = clause.Story.InstanceId } : Dated(relation, time?.Key, null);
        }

        private FactTime Dated(string relation, string? key, string? eventId)
        {
            var days = FactTime.Resolve(key, _engine._clock.UtcNow);
            return new FactTime { Relation = relation, Key = key, From = days?.From, To = days?.To, EventId = eventId };
        }

        /// <summary>
        /// When a state read from this clause holds. The clause's tense dates only what the clause itself says ("Dustin had a
        /// car", "Rex was big"); what its noun phrases carry ("Dustin's car", "a dog named Rex", "two dogs") is undated.
        /// </summary>
        private static FactTime? StateTime(Clause clause, string type, RefNode from, RefNode to, RgNoun? phrase)
        {
            var core = RelationType.Parse(type).Core;
            if (!FactTimeline.IsState(core)) return null;
            var tree = clause.Tree;
            bool Argument(RefNode node) => node.Noun is { } noun
                && (tree.Subjects.Contains(noun) || tree.DirectObjects.Contains(noun) || tree.IndirectObjects.Contains(noun)
                    || tree.Complements.Contains(noun) || tree.Prepositions.Any(p => p.Object == noun) || tree.Complements.Any(c => c.Prepositions.Any(p => p.Object == noun)));
            var said = phrase == null && PhraseOf(from, to) == null && (Argument(from) || from.Noun == null) && (Argument(to) || to.Noun == null);
            if (!said) return new FactTime { Relation = FactTime.Undated };
            return Arrives(clause, core, from, to) ? new FactTime { Relation = FactTime.Since, Key = clause.When?.Key, From = clause.When?.From, To = clause.When?.To, EventId = clause.Story.InstanceId } : clause.When;
        }

        /// <summary>"Put the book on the table", "ran into the house", "arrived in Rome": where it is from then on, not only where it once was.</summary>
        private static bool Arrives(Clause clause, string core, RefNode from, RefNode to)
        {
            if (!FactTimeline.IsPlace(core) || to.Noun != null && Lexicon.Nowhere.Contains(to.Noun.Lemma.ToLowerInvariant()) || clause.Mood == "interrogative" || clause.ClauseOperators.Any() || !Happened(clause)) return false;
            var verb = clause.Tree.Verbs[0];
            if (from.Noun is { } thing && clause.Tree.DirectObjects.Contains(thing)) return Lexicon.PlacementVerbs.Contains(verb.Lemma);
            return verb.Lemma == "arrive" || verb.Prime == "MOVE" && (to.Prep is "into" or "onto");
        }

        private static bool Happened(Clause clause) => clause.Tree.Verbs.FirstOrDefault() is { } verb
            && (verb.Aspect == "perfect" || clause.Story.Tense == "past" && verb.Aspect == "simple");

        /// <summary>
        /// A state an event ended or began: selling ends having. Written only when the event is plainly said to have happened,
        /// to something in particular: "did not sell", "may sell", "wants to sell", "is selling", "sells cars" change nothing.
        /// </summary>
        private void EmitChange(Clause clause, PrimeMolecule molecule, MoleculeComponent component, Match match)
        {
            var verb = clause.Tree.Verbs[0];
            if (clause.ClauseOperators.Any() || clause.Mood == "interrogative" || verb.Modal != null && clause.Story.Tense != "future") return;
            var happened = Happened(clause);
            var place = FactTimeline.IsPlace(RelationType.Parse(component.Relation).Core);
            // What has not happened yet has ended nothing; it is only expected to
            if (!happened && (clause.Story.Tense != "future" || component.Time == FactTime.Until)) return;
            var time = clause.Tree.Times.FirstOrDefault(t => t.Relation is "before" or "after" or "now" && t.Key != "now");
            foreach (var from in ResolveRef(component.From, clause, match))
            foreach (var to in ResolveRef(component.To, clause, match))
            {
                if (from.Scope != EdgeScope.Instance || to.Scope != EdgeScope.Instance || to.Noun != null && Lexicon.EventNouns.Contains(to.Noun.Lemma)) continue;
                // "Came to the conclusion", "arrived in March": nowhere to be
                if (place && (from.Id == to.Id || to.Noun is { } goal && Lexicon.Nowhere.Contains(goal.Lemma.ToLowerInvariant()))) continue;
                Emit(clause, component.Relation, from, to, $"molecule:{molecule.Name}", molecule.Name, 0, Array.Empty<string>(), from.Noun?.NodeId,
                    when: Dated(happened ? component.Time! : FactTime.Future, time?.Key, clause.Story.InstanceId));
            }
        }

        // ------------------------------------------------------------------ collection

        private static void CollectNouns(Clause clause)
        {
            var tree = clause.Tree;
            var list = clause.Nouns;
            void Add(RgNoun noun, NounSlot slot, string role)
            {
                if (noun.Possessor != null) Add(noun.Possessor, NounSlot.Possessor, "possessor");
                list.Add((noun, slot, role));
                if (noun.Appositive != null)
                {
                    list.Add((noun.Appositive, NounSlot.Appositive, "appositive"));
                    clause.AppositiveHeads[noun.Appositive] = noun;
                }
                foreach (var prep in noun.Prepositions.Where(p => p.Object != null)) Add(prep.Object!, NounSlot.PrepositionObject, "pobj");
            }

            foreach (var n in tree.Subjects) Add(n, NounSlot.Subject, "subject");
            // "Dustin gave Maria her book": her can mean Maria, who comes first
            foreach (var n in tree.IndirectObjects.Where(n => n.IsProperNoun)) Add(n, NounSlot.IndirectObject, "indirect_object");
            foreach (var n in tree.DirectObjects) Add(n, NounSlot.Object, "object");
            foreach (var n in tree.IndirectObjects.Where(n => !n.IsProperNoun)) Add(n, NounSlot.IndirectObject, "indirect_object");
            foreach (var n in tree.Complements.Where(c => !c.IsAdjective)) Add(n, NounSlot.Complement, "complement");
            foreach (var n in tree.Complements.Where(c => c.IsAdjective && c.Than != null)) Add(n.Than!, NounSlot.Than, "than");
            // Standards of comparison ("like a wolf", "the same as Max") refer to kinds or individuals, never new referents
            foreach (var p in tree.Prepositions.Where(p => p.Object != null))
                Add(p.Object!, p.Preposition is "like" or "as" or "the same as" ? NounSlot.Than : NounSlot.PrepositionObject, "pobj");
        }

        private static void CollectAdjectives(Clause clause)
        {
            var tree = clause.Tree;
            var owners = tree.Subjects.Cast<RgNoun>().ToList();
            if (tree.Verbs.FirstOrDefault()?.Voice == "passive") owners = tree.DirectObjects.Cast<RgNoun>().ToList();
            foreach (var complement in tree.Complements.Where(c => c.IsAdjective))
                clause.Adjectives.Add(new AdjectiveRef(complement.Lemma, complement.Text, complement.Intensifiers, complement.Degree, owners, complement.Than, complement.WhWord));
            foreach (var (noun, slot, _) in clause.Nouns)
            {
                // "Sundance is a great dog": in a predicate nominal the adjective describes the subject, not every dog
                var predicateNominal = slot == NounSlot.Complement && clause.Resolved.TryGetValue(noun, out var resolved)
                    && resolved.Scope == EdgeScope.Typical && tree.Verbs.FirstOrDefault()?.Lemma == "be" && owners.Count > 0;
                // "an old dog named Rex": old describes Rex, not dogs in general
                var adjectiveOwners = slot == NounSlot.Appositive && clause.AppositiveHeads.TryGetValue(noun, out var head) ? new List<RgNoun> { head }
                    : predicateNominal ? owners
                    : new List<RgNoun> { noun };
                foreach (var modifier in noun.Modifiers.Where(m => m.Type == "adjective"))
                    clause.Adjectives.Add(new AdjectiveRef(modifier.Lemma.Length > 0 ? modifier.Lemma : modifier.Text.ToLowerInvariant(), modifier.Text,
                        modifier.Intensifiers, modifier.Degree, adjectiveOwners, null, Phrase: noun));
            }
        }

        private IEnumerable<RgNoun> NounsIn(string? role, Clause clause) => role switch
        {
            null or "" or "any" => clause.Nouns.Select(n => n.Noun),
            "subject" => clause.Tree.Subjects,
            "object" => clause.Tree.DirectObjects,
            "indirect_object" => clause.Tree.IndirectObjects,
            "complement" => clause.Tree.Complements.Where(c => !c.IsAdjective),
            "pobj" => clause.Nouns.Where(n => n.Role == "pobj").Select(n => n.Noun),
            "possessor" => clause.Nouns.Where(n => n.Role == "possessor").Select(n => n.Noun),
            "than" => clause.Nouns.Where(n => n.Role == "than").Select(n => n.Noun),
            "argument" => clause.Nouns.Where(n => n.Role is "subject" or "object" or "indirect_object" or "complement" or "appositive").Select(n => n.Noun),
            "appositive" => clause.Nouns.Where(n => n.Role == "appositive").Select(n => n.Noun),
            _ => Enumerable.Empty<RgNoun>()
        };

        private IEnumerable<AdjectiveRef> AdjectivesIn(string? role, Clause clause) => role switch
        {
            "complement" => clause.Adjectives.Where(a => clause.Tree.Complements.Any(c => c.IsAdjective && c.Lemma == a.Lemma)),
            "modifier" => clause.Adjectives.Where(a => !clause.Tree.Complements.Any(c => c.IsAdjective && c.Lemma == a.Lemma && a.Owners.SequenceEqual(clause.Tree.Subjects))),
            _ => clause.Adjectives
        };

        // ------------------------------------------------------------------ conditions

        private bool ConditionHolds(Condition c, Clause clause, Match match)
        {
            var tree = clause.Tree;
            var verb = tree.Verbs.FirstOrDefault();
            var lemmas = new HashSet<string>(c.Lemmas, StringComparer.OrdinalIgnoreCase);
            bool Matched<T>(IEnumerable<T> items, List<T> into)
            {
                var list = items.ToList();
                into.AddRange(list);
                return list.Count > 0;
            }

            switch (c.Test)
            {
                case "verb_is":
                    return verb?.Lemma == "be"
                        && (c.ComplementIsNoun != true || Matched(tree.Complements.Where(x => !x.IsAdjective), match.Nouns))
                        && (c.ComplementType != "adjective" || tree.Complements.Any(x => x.IsAdjective))
                        && (c.ComplementType != "preposition" || tree.Prepositions.Count > 0);
                case "verb_has":
                    return verb != null && verb.Prime == "HAVE" && (c.ObjectIsThing != true || Matched(tree.DirectObjects, match.Nouns));
                case "objectIsThing":
                    return tree.DirectObjects.Count > 0
                        && (c.ModifierIsAdjective != true || Matched(AdjectivesIn("any", clause).Where(a => a.Owners.Any(o => tree.DirectObjects.Contains(o))), match.Adjectives));
                case "verb_lemma":
                    return verb != null && lemmas.Contains(verb.Lemma);
                case "verb_prime":
                    return verb != null && lemmas.Contains(verb.Prime);
                case "has_role":
                    return c.Role switch
                    {
                        "adjective" => Matched(AdjectivesIn("complement", clause), match.Adjectives),
                        "clause" => Matched(tree.Clauses, match.Clauses),
                        "verb" => verb != null,
                        _ => Matched(NounsIn(c.Role, clause), match.Nouns)
                    };
                case "noun_lemma":
                    return Matched(NounsIn(c.Role, clause).Where(n => lemmas.Contains(n.Lemma)), match.Nouns);
                case "noun_class":
                    return Matched(NounsIn(c.Role, clause).Where(n => !n.IsProperNoun && !n.IsPronoun && Lexicon.InNounClass(n.Lemma, c.Value ?? "")), match.Nouns);
                case "common_noun":
                    // Lemmas / Value name noun classes to exclude
                    return Matched(NounsIn(c.Role, clause).Where(n => !n.IsProperNoun && !n.IsPronoun && n.PrimeConcept == null && !n.Headless
                        && (c.Value == null || !Lexicon.InNounClass(n.Lemma, c.Value))
                        && !c.Lemmas.Any(cls => Lexicon.InNounClass(n.Lemma, cls))), match.Nouns);
                case "deixis":
                    return Matched(NounsIn(c.Role, clause).Where(n => n.Deixis == c.Value), match.Nouns);
                case "prime_concept":
                    return Matched(NounsIn(c.Role, clause).Where(n => n.PrimeConcept != null && lemmas.Contains(n.PrimeConcept)), match.Nouns);
                case "quantifier":
                    return Matched(NounsIn(c.Role, clause).Where(n => n.Quantifier != null && lemmas.Contains(n.Quantifier)), match.Nouns);
                case "determiner":
                    return Matched(NounsIn(c.Role, clause).Where(n => n.Determiner != null && lemmas.Contains(n.Determiner)
                        || c.Value == "demonstrative" && (n.Demonstrative || n.IsPronoun && n.Lemma is "this" or "that")), match.Nouns);
                case "negative_noun":
                    return Matched(NounsIn(c.Role, clause).Where(n => n.Negative), match.Nouns);
                case "possessor":
                    // Value: the possessed noun's class (body_part: "Dustin's hair")
                    return Matched(NounsIn(c.Role, clause).Where(n => n.Possessor != null && (c.Value == null || Lexicon.InNounClass(n.Lemma, c.Value))), match.Nouns);
                case "appositive":
                    return Matched(NounsIn(c.Role, clause).Where(n => n.Appositive != null), match.Nouns);
                case "possessive_complement":
                    return Matched(tree.Complements.Where(x => x.IsPronoun && x.Text.ToLowerInvariant() is "mine" or "yours" or "his" or "hers" or "ours" or "theirs"), match.Nouns);
                case "of_phrase":
                    return Matched(NounsIn(c.Role, clause).Where(n => n.Prepositions.Any(p => p.Preposition == "of" && p.Object != null)
                        && (lemmas.Count == 0 || lemmas.Contains(n.Lemma))), match.Nouns);
                case "adjective":
                    return Matched(AdjectivesIn(c.Role, clause).Where(a => lemmas.Count == 0 || lemmas.Contains(a.Lemma)), match.Adjectives);
                case "adjective_prime":
                    return Matched(AdjectivesIn(c.Role, clause).Where(a => Lexicon.AdjectivePrimes.TryGetValue(a.Lemma, out var p) && lemmas.Contains(p.Prime)), match.Adjectives);
                case "adjective_class":
                    // Value names one dimension (color); without it any adjective that gives a dimension's value matches
                    return Matched(AdjectivesIn(c.Role, clause).Where(a => Lexicon.AdjectiveDimensions(a.Lemma).Any(d => c.Value == null || d == c.Value)),
                        match.Adjectives);
                case "intensifier":
                {
                    var hits = AdjectivesIn(c.Role, clause).Where(a => a.Intensifiers.Any(lemmas.Contains)).ToList();
                    foreach (var hit in hits) match.Intensifiers.UnionWith(hit.Intensifiers.Where(lemmas.Contains));
                    return Matched(hits, match.Adjectives);
                }
                case "comparative":
                    return Matched(AdjectivesIn(c.Role, clause).Where(a => a.Degree == (c.Value ?? "comparative")), match.Adjectives);
                case "preposition":
                {
                    var preps = (c.Role == "noun"
                            ? clause.Nouns.SelectMany(n => n.Noun.Prepositions)
                            : c.Role == "verb" ? tree.Prepositions : tree.Prepositions.Concat(clause.Nouns.SelectMany(n => n.Noun.Prepositions)))
                        .Where(p => lemmas.Contains(p.Preposition)).ToList();
                    match.Nouns.AddRange(preps.Where(p => p.Object != null).Select(p => p.Object!));
                    return Matched(preps, match.Preps);
                }
                case "existential":
                    return tree.Existential;
                case "negated":
                    return verb?.Negated == true;
                case "modal_prime":
                    return verb?.ModalPrime != null && lemmas.Contains(verb.ModalPrime);
                case "modal":
                    return verb?.Modal != null && lemmas.Contains(verb.Modal);
                case "adverb":
                    return tree.Modifiers.Any(m => (lemmas.Count == 0 || lemmas.Contains(m.Lemma)) && (c.Value == null || m.Type == c.Value));
                case "time":
                    return Matched(tree.Times.Where(t => (lemmas.Count == 0 || lemmas.Contains(t.Key)) && (c.Value == null || t.Relation == c.Value)), match.Times);
                case "tense":
                    return verb != null && lemmas.Contains(verb.Tense);
                case "aspect":
                    return verb != null && lemmas.Contains(verb.Aspect);
                case "clause":
                    return Matched(tree.Clauses.Where(x => (lemmas.Count == 0 || x.Marker != null && lemmas.Contains(x.Marker)) && (c.Value == null || x.Relation == c.Value)), match.Clauses);
                case "mood":
                    return lemmas.Contains(clause.Mood);
                case "wh":
                    return tree.WhWord != null && lemmas.Contains(tree.WhWord) && clause.Story.ParentInstanceId == null
                        || tree.Modifiers.Any(m => m.Type == "wh" && lemmas.Contains(m.Lemma))
                        || Matched(NounsIn(c.Role, clause).Where(n => n.WhWord != null && lemmas.Contains(n.WhWord)), match.Nouns);
                case "scope":
                    return Matched(NounsIn(c.Role, clause).Where(n => clause.Resolved.TryGetValue(n, out var r) && r.Scope.ToString() == c.Value), match.Nouns);
                case "has_verb":
                    return verb != null;
                case "transitive":
                    return tree.DirectObjects.Count > 0;
                default:
                    throw new InvalidOperationException($"Unknown Prime Script condition test '{c.Test}'.");
            }
        }

        /// <summary>
        /// What a conjoined clause shares with the clause before it. "Penguins cannot fly or swim": the second verb has no
        /// auxiliary of its own, so it shares NOT and CAN. "Penguins cannot fly, but they can swim": it brings its own modal,
        /// so it shares nothing; and "but" or "yet" mark a contrast, so a negation never carries across them.
        /// </summary>
        private static IEnumerable<string> ConjunctOperators(IEnumerable<string> operators, RgTreeDto conjunct)
        {
            if (conjunct.Verbs.FirstOrDefault() is { } verb && (verb.Modal != null || verb.Negated)) return Array.Empty<string>();
            return conjunct.Marker is "but" or "yet" ? operators.Where(op => op != "NOT") : operators;
        }

        // ------------------------------------------------------------------ actions

        private void RegisterOperator(Clause clause, Match match, Action action)
        {
            var op = action.Operator!;
            if (!_operatorScripts.TryGetValue(op, out var scripts)) _operatorScripts[op] = scripts = new SortedSet<string>(StringComparer.Ordinal);
            scripts.Add(match.Script.ScriptId);
            var scope = action.OperatorScope ?? "self";
            if (scope == "self") clause.SelfOperators.Add(op);
            else if (scope == "content") clause.ContentOperators.Add(op);
            else if (scope.StartsWith("marker:"))
            {
                var marker = scope["marker:".Length..];
                if (!clause.MarkerOperators.TryGetValue(marker, out var list)) clause.MarkerOperators[marker] = list = new List<string>();
                list.Add(op);
            }
            else if (scope == "intensifier")
            {
                foreach (var intensifier in match.Intensifiers) clause.IntensifierOperators[intensifier] = op;
            }
            else if (scope == "from:matched")
            {
                foreach (var noun in match.Nouns)
                {
                    if (!clause.Resolved.TryGetValue(noun, out var node)) continue;
                    if (!clause.FromOperators.TryGetValue(node.Id, out var list)) clause.FromOperators[node.Id] = list = new List<string>();
                    if (!list.Contains(op)) list.Add(op);
                }
            }
            else throw new InvalidOperationException($"Unknown operator scope '{scope}' in script {match.Script.ScriptId}.");
        }

        private void RunRelation(Clause clause, Match match, Action action, int actionIndex)
        {
            var pairs = PairRefs(action.From, action.To, clause, match);
            if (pairs == null)
            {
                var froms = ResolveRef(action.From ?? "subject", clause, match);
                var tos = ResolveRef(action.To ?? "object", clause, match);
                pairs = froms.SelectMany(f => tos.Select(t => (f, t))).ToList();
            }

            foreach (var (from, to) in pairs)
            {
                var type = Placeholders(action.CreateRelation!, clause, match, from, to);
                // Lexical facts and story-anchored edges (links, time, place) are not wrapped: the story records its own operators
                var unwrapped = match.Script.Lexical || IsStory(from);
                var wrappers = unwrapped ? new List<string>()
                    : OperatorsFor(clause, match.Script.Presupposed, PhraseOf(from, to)).Concat(FromOperators(clause, from)).ToList();
                if (to.Adjective != null && !unwrapped) wrappers.AddRange(IntensifierOperators(clause, to.Adjective));
                if (action.Wrap != null) wrappers.Add(action.Wrap);
                Emit(clause, Compose(wrappers, type), from, to, match.Script.ScriptId, match.Script.PrimeType, actionIndex, wrappers, from.Noun?.NodeId,
                    match.Script.Lexical ? new Dictionary<string, string> { ["lexical"] = "true" } : null,
                    unwrapped ? null : StateTime(clause, type, from, to, null));
                // "John no longer owns the truck": he does not now, and he did
                if (!unwrapped && clause.Tree.Verbs.FirstOrDefault()?.Ceased == true && wrappers is ["NOT"] && FactTimeline.IsState(type))
                    Emit(clause, type, from, to, match.Script.ScriptId, match.Script.PrimeType, actionIndex, Array.Empty<string>(), from.Noun?.NodeId,
                        when: new FactTime { Relation = FactTime.Until, EventId = clause.Story.InstanceId });
                if (type == "HAS" && wrappers.Count == 0) RememberPossession(clause, from, to);
            }
        }

        /// <summary>
        /// "Dustin has a dog named Rex." makes Rex the referent of a later "Dustin's dog" (and of "Dustin's Rex");
        /// "Dustin has brown hair." makes that hair "Dustin's hair". Only plain asserted possession counts:
        /// a question, negation or hypothetical introduces no possessed individual.
        /// </summary>
        private void RememberPossession(Clause clause, RefNode owner, RefNode possessed)
        {
            if (owner.Scope != EdgeScope.Instance || possessed.Scope != EdgeScope.Instance || possessed.Noun == null) return;
            if (!clause.Resolved.TryGetValue(possessed.Noun, out var resolved)) return;
            foreach (var lemma in new[] { resolved.Lemma, possessed.Noun.Appositive?.Lemma })
            {
                if (!string.IsNullOrEmpty(lemma)) _discourse.PossessedReferents.TryAdd($"{owner.Id}|{lemma}", possessed.Id);
            }
        }

        private void RunDescriptor(Clause clause, Match match, Action action, int actionIndex)
        {
            var things = ResolveRef(action.CreateDescriptor!, clause, match);
            var desc = action.Desc ?? "modifier";
            foreach (var thing in things)
            {
                IEnumerable<AdjectiveRef> adjectives = desc switch
                {
                    "modifier" => clause.Adjectives.Where(a => thing.Noun != null && a.Owners.Contains(thing.Noun) && a.Than == null && !IsComplement(clause, a)),
                    "adjective" => clause.Adjectives.Where(a => thing.Noun != null && a.Owners.Contains(thing.Noun) && IsComplement(clause, a)),
                    _ => clause.Adjectives.Where(a => thing.Noun != null && a.Owners.Contains(thing.Noun))
                };
                if (match.Adjectives.Count > 0) adjectives = adjectives.Where(a => match.Adjectives.Contains(a));

                if (desc.StartsWith('#'))
                {
                    EmitDescriptor(clause, match, action, actionIndex, thing, desc[1..], Array.Empty<string>(), null, null, null);
                    continue;
                }
                foreach (var adjective in adjectives.ToList())
                {
                    var lemma = adjective.Lemma;
                    string? intensity = null;
                    if (desc == "prime")
                    {
                        if (!Lexicon.AdjectivePrimes.TryGetValue(adjective.Lemma, out var prime)) continue;
                        lemma = prime.Prime;
                        intensity = prime.Intensity;
                    }
                    EmitDescriptor(clause, match, action, actionIndex, thing, lemma, IntensifierOperators(clause, adjective), intensity, adjective.Wh,
                        adjective.Phrase);
                }
            }
        }

        /// <param name="phrase">The noun an attributive adjective sits in ("the big dog"): if it refers, the description is taken for granted.</param>
        private void EmitDescriptor(Clause clause, Match match, Action action, int actionIndex, RefNode thing, string adjective,
            IEnumerable<string> intensifierWrappers, string? intensity, string? wh, RgNoun? phrase)
        {
            var wrappers = OperatorsFor(clause, presupposed: true, phrase).Concat(FromOperators(clause, thing)).Concat(intensifierWrappers).ToList();
            if (intensity != null) wrappers.Add(intensity);
            if (action.Wrap != null) wrappers.Add(action.Wrap);
            // "How big is Rex?": the adjective only names the dimension asked about
            Emit(clause, Compose(wrappers, "DESCRIPTOR"), thing, new RefNode(SemanticNode.BuildId(adjective), adjective, EdgeScope.Typical),
                match.Script.ScriptId, match.Script.PrimeType, actionIndex, wrappers, thing.Noun?.NodeId,
                wh != null ? new Dictionary<string, string> { ["wh"] = wh } : null, StateTime(clause, "DESCRIPTOR", thing, thing, phrase));
            if (clause.Tree.Verbs.FirstOrDefault()?.Ceased == true && wrappers is ["NOT"])
                Emit(clause, "DESCRIPTOR", thing, new RefNode(SemanticNode.BuildId(adjective), adjective, EdgeScope.Typical), match.Script.ScriptId,
                    match.Script.PrimeType, actionIndex, Array.Empty<string>(), thing.Noun?.NodeId,
                    when: new FactTime { Relation = FactTime.Until, EventId = clause.Story.InstanceId });
        }

        private static bool IsComplement(Clause clause, AdjectiveRef adjective) =>
            clause.Tree.Complements.Any(c => c.IsAdjective && c.Lemma == adjective.Lemma) && adjective.Owners.Count > 0
            && clause.Tree.Subjects.Concat(clause.Tree.DirectObjects).Contains(adjective.Owners[0]);

        private IEnumerable<string> IntensifierOperators(Clause clause, AdjectiveRef adjective) =>
            adjective.Intensifiers.Where(clause.IntensifierOperators.ContainsKey).Select(i => clause.IntensifierOperators[i]).Distinct();

        private static IEnumerable<string> FromOperators(Clause clause, RefNode from) =>
            clause.FromOperators.TryGetValue(from.Id, out var ops) ? ops : Enumerable.Empty<string>();

        /// <summary>What a presupposition escapes: the clause denies, doubts or allows its own claim, not what its phrases refer to.</summary>
        private static readonly HashSet<string> PresuppositionEscapes = new(StringComparer.Ordinal) { "NOT", "MAYBE", "CAN" };

        /// <summary>
        /// The clause operators that reach a relation read off <paramref name="phrase"/>. A presupposed relation (a flagged
        /// script's, or any attributive adjective's) escapes negation and modality when the phrase refers ("the big dog", "Dustin's hair"); in the predicate
        /// ("Sundance is not a great dog") or introduced under the operator ("does not have brown hair") it is the claim.
        /// </summary>
        private static IEnumerable<string> OperatorsFor(Clause clause, bool presupposed, RgNoun? phrase)
        {
            var referring = phrase != null && (phrase.Definite || phrase.Demonstrative || phrase.Possessor != null || phrase.IsProperNoun || phrase.IsPronoun);
            return presupposed && referring && !clause.Tree.Complements.Contains(phrase!)
                ? clause.ClauseOperators.Where(o => !PresuppositionEscapes.Contains(o))
                : clause.ClauseOperators;
        }

        /// <summary>
        /// The noun phrase a paired relation was read from, whichever way the relation points: the possessed noun of X's Y,
        /// the head of Y of X; else none.
        /// </summary>
        private static RgNoun? PhraseOf(RefNode from, RefNode to)
        {
            foreach (var (a, b) in new[] { (from.Noun, to.Noun), (to.Noun, from.Noun) })
            {
                if (a == null || b == null) continue;
                if (b.Possessor == a) return b;
                if (b.Prepositions.Any(p => p.Object == a)) return b;
            }
            return null;
        }

        /// <summary>What a noun's own phrase describes: the noun, or in "Rex is a dog with brown hair" the one said to be that.</summary>
        private static IReadOnlyList<RgNoun> Described(Clause clause, RgPreposition prep)
        {
            var head = clause.Nouns.Select(n => n.Noun).FirstOrDefault(n => n.Prepositions.Contains(prep));
            if (head == null) return Array.Empty<RgNoun>();
            return clause.Reading.IsBe && clause.Tree.Complements.Contains(head) && Node(clause, head)?.Scope == EdgeScope.Typical ? clause.Tree.Subjects : new[] { head };
        }

        /// <summary>Paired references (possessor→possessed, of_head→of_object, subject→than, first_subject→other_subjects).</summary>
        private List<(RefNode, RefNode)>? PairRefs(string? from, string? to, Clause clause, Match match)
        {
            var pairs = new List<(RefNode, RefNode)>();
            switch (from, to)
            {
                case ("possessor", "possessed") or ("possessed", "possessor"):
                    foreach (var (noun, _, _) in clause.Nouns.Where(n => n.Noun.Possessor != null && (match.Nouns.Count == 0 || match.Nouns.Contains(n.Noun))))
                    {
                        var possessed = Node(clause, noun);
                        var possessor = Node(clause, noun.Possessor!);
                        if (possessed == null || possessor == null) continue;
                        pairs.Add(from == "possessor" ? (possessor, possessed) : (possessed, possessor));
                    }
                    return pairs;
                case ("of_head", "of_object") or ("of_object", "of_head"):
                    foreach (var noun in (match.Nouns.Count > 0 ? match.Nouns : clause.Nouns.Select(n => n.Noun)).Distinct())
                    {
                        foreach (var prep in noun.Prepositions.Where(p => p.Preposition == "of" && p.Object != null))
                        {
                            var head = Node(clause, noun);
                            var obj = Node(clause, prep.Object!);
                            if (head == null || obj == null) continue;
                            pairs.Add(from == "of_head" ? (head, obj) : (obj, head));
                        }
                    }
                    return pairs;
                case ("located", "matched_pobj"):
                    foreach (var prep in match.Preps.Where(p => p.Object != null))
                    {
                        // "put the book on the table": the book is on it, not whoever put it there
                        var ofVerb = clause.Tree.Prepositions.Contains(prep);
                        var located = !ofVerb ? Described(clause, prep)
                            : Lexicon.PlacementVerbs.Contains(clause.Reading.VerbLemma) && clause.Tree.DirectObjects.Count > 0 ? clause.Tree.DirectObjects
                            : clause.Tree.Subjects;
                        foreach (var noun in located)
                        {
                            // "a book on birds", "cats in houses": only one thing at one place is somewhere
                            if (Node(clause, noun) is not { } thing || Node(clause, prep.Object!) is not { } place) continue;
                            if (!ofVerb && (thing.Scope != EdgeScope.Instance || place.Scope != EdgeScope.Instance
                                || Lexicon.InNounClass(noun.Lemma, "words") || Lexicon.InNounClass(prep.Object!.Lemma, "time"))) continue;
                            pairs.Add((thing, place));
                        }
                    }
                    return pairs;
                case ("with_head", "with_object"):
                    foreach (var prep in match.Preps.Where(p => p.Object is { IsProperNoun: false, IsPronoun: false } o && !Lexicon.InNounClass(o.Lemma, "person")))
                    {
                        foreach (var noun in Described(clause, prep))
                        {
                            if (Node(clause, noun) is { } holder && Node(clause, prep.Object!) is { } held
                                && (holder.Scope == EdgeScope.Instance || clause.Tree.Subjects.Contains(noun))) pairs.Add((holder, held));
                        }
                    }
                    return pairs;
                case ("appositive_head", "appositive"):
                    foreach (var (description, headNoun) in clause.AppositiveHeads)
                    {
                        var headNode = Node(clause, headNoun);
                        var descriptionNode = Node(clause, description);
                        if (headNode != null && descriptionNode != null) pairs.Add((headNode, descriptionNode));
                    }
                    return pairs;
                case ("adjective", "adjective_class"):
                    // brown → color; short → height and length
                    foreach (var adjective in match.Adjectives.DistinctBy(a => a.Lemma))
                    {
                        foreach (var dimension in Lexicon.AdjectiveDimensions(adjective.Lemma))
                            pairs.Add((Literal(adjective.Lemma) with { Adjective = adjective }, Literal(dimension)));
                    }
                    return pairs;
                case ("adjective_owner", "than"):
                    foreach (var adjective in (match.Adjectives.Count > 0 ? match.Adjectives : clause.Adjectives).Where(a => a.Than != null))
                    {
                        var than = Node(clause, adjective.Than!);
                        foreach (var owner in adjective.Owners)
                        {
                            var ownerNode = Node(clause, owner);
                            if (ownerNode != null && than != null) pairs.Add((ownerNode with { Adjective = adjective }, than));
                        }
                    }
                    return pairs;
                default:
                    return null;
            }
        }

        private List<RefNode> ResolveRef(string reference, Clause clause, Match match)
        {
            var tree = clause.Tree;
            List<RefNode> Nouns(IEnumerable<RgNoun> nouns) => nouns.Select(n => Node(clause, n)).Where(n => n != null).Select(n => n!).ToList();

            if (reference.StartsWith('#'))
            {
                var literal = reference[1..];
                if (literal == "{count}")
                    return match.Nouns.Where(n => n.Count != null).Select(n => n.Count!).Distinct().Select(Literal).ToList();
                return new List<RefNode> { Literal(literal) };
            }
            if (reference.StartsWith("pobj:"))
            {
                var preps = reference["pobj:".Length..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                return tree.Prepositions.Concat(tree.Complements.SelectMany(c => c.Prepositions))
                    .Where(p => p.Object != null && preps.Contains(p.Preposition))
                    .Select(p => Node(clause, p.Object!) is { } node ? node with { Prep = p.Preposition } : null)
                    .Where(n => n != null).Select(n => n!).ToList();
            }
            // Only what one can be in: "the kitchen", "Texas". A name nothing is known of is one after a verb of motion ("went to
            // Rome"), but not as what was left ("left Maria").
            if (reference.StartsWith("place:"))
            {
                var inner = reference["place:".Length..];
                var toward = tree.Prepositions.Any(p => p.Preposition is "to" or "into");
                return ResolveRef(inner == "object" ? inner : $"pobj:{inner}", clause, match)
                    .Where(n => n.Noun != null && IsSomewhere(n, assume: inner != "object" && toward)).ToList();
            }
            if (reference.StartsWith("clause:"))
            {
                var key = reference["clause:".Length..];
                return clause.Children
                    .Where(c => string.Equals(c.Clause.Marker, key, StringComparison.OrdinalIgnoreCase) || c.Clause.Relation == key || key == "any")
                    .Select(c => StoryNode(c.Story)).ToList();
            }
            if (reference.StartsWith("matched:"))
            {
                var role = reference["matched:".Length..];
                var inRole = NounsIn(role, clause).ToHashSet(ReferenceEqualityComparer.Instance);
                return Nouns(match.Nouns.Where(n => inRole.Contains(n)).Distinct());
            }

            switch (reference)
            {
                case "subject": return Nouns(tree.Subjects);
                case "object": return Nouns(tree.DirectObjects);
                case "lone_subject": return tree.DirectObjects.Count > 0 ? new List<RefNode>() : Nouns(tree.Subjects);
                case "indirect_object": return Nouns(tree.IndirectObjects);
                case "complement": return Nouns(tree.Complements.Where(c => !c.IsAdjective));
                case "first_subject": return Nouns(tree.Subjects.Take(1));
                case "other_subjects": return Nouns(tree.Subjects.Skip(1));
                case "matched": return Nouns(match.Nouns.Distinct());
                case "matched_pobj": return Nouns(match.Preps.Where(p => p.Object != null).Select(p => p.Object!));
                case "of_object":
                    return Nouns((match.Nouns.Count > 0 ? match.Nouns : clause.Nouns.Select(n => n.Noun))
                        .SelectMany(n => n.Prepositions.Where(p => p.Preposition == "of" && p.Object != null).Select(p => p.Object!)));
                case "matched_typical":
                    return match.Nouns.Distinct().Select(n => Literal(clause.Resolved.TryGetValue(n, out var r) ? r.Lemma : n.Lemma)).DistinctBy(n => n.Id).ToList();
                case "previous_same_lemma":
                    return match.Nouns.Select(n => clause.Resolved.TryGetValue(n, out var r) && r.PreviousSameLemmaId != null
                        ? new RefNode(r.PreviousSameLemmaId, r.Lemma, EdgeScope.Instance)
                        : Literal(n.Lemma)).ToList();
                case "adjective":
                    return (match.Adjectives.Count > 0 ? match.Adjectives : AdjectivesIn("complement", clause).ToList())
                        .Select(a => Literal(a.Lemma) with { Adjective = a }).ToList();
                case "adjective_owner":
                    return (match.Adjectives.Count > 0 ? match.Adjectives : clause.Adjectives)
                        .SelectMany(a => a.Owners.Select(o => Node(clause, o) is { } node ? node with { Adjective = a } : null))
                        .Where(n => n != null).Select(n => n!).ToList();
                case "than": return Nouns(clause.Adjectives.Where(a => a.Than != null).Select(a => a.Than!));
                case "story": return new List<RefNode> { StoryNode(clause.Story) };
                case "parent_story":
                    return clause.Story.ParentInstanceId == null ? new List<RefNode>()
                        : new List<RefNode> { new(clause.Story.ParentInstanceId, "story", EdgeScope.Instance) };
                case "time":
                    return (match.Times.Count > 0 ? match.Times : tree.Times).Select(t => Literal(t.Key)).ToList();
                case "verb":
                    return tree.Verbs.Take(1).Select(v => Literal(v.Lemma)).ToList();
                case "object_or_story":
                    return tree.DirectObjects.Count > 0 ? Nouns(tree.DirectObjects) : new List<RefNode> { StoryNode(clause.Story) };
                case "@speaker": return new List<RefNode> { new(_discourse.SpeakerId, "I", EdgeScope.Instance) };
                case "@addressee": return new List<RefNode> { new(_discourse.AddresseeId, "you", EdgeScope.Instance) };
                case "@here": return new List<RefNode> { new($"here:{_discourse.SpeakerId}", "here", EdgeScope.Instance) };
                case "possessive_owner":
                    // "is mine" → the speaker; "is yours" → the addressee
                    return tree.Complements.Where(c => c.IsPronoun).Select(c => c.Deixis switch
                    {
                        "speaker" => new RefNode(_discourse.SpeakerId, "I", EdgeScope.Instance),
                        "addressee" => new RefNode(_discourse.AddresseeId, "you", EdgeScope.Instance),
                        _ => Node(clause, c)
                    }).Where(n => n != null).Select(n => n!).ToList();
                default:
                    throw new InvalidOperationException($"Unknown Prime Script reference '{reference}'.");
            }
        }

        private static RefNode Literal(string name) => new(SemanticNode.BuildId(name), name, EdgeScope.Typical);

        private static bool IsStory(RefNode node) => node.Id.StartsWith("story:", StringComparison.Ordinal);

        private static RefNode StoryNode(StoryInstance story) =>
            new(story.InstanceId, story.Event.Length > 0 ? $"story:{story.Event}" : "story", EdgeScope.Instance);

        private bool IsSomewhere(RefNode node, bool assume)
        {
            if (!node.Noun!.IsProperNoun) return Lexicon.InNounClass(node.Noun.Lemma, "place");
            if (_discourse.Said.Any(f => f.To == node.Id && (f.Type is "BE_SOMEWHERE" or "INSIDE"))) return true;
            if (_discourse.Pass?.Names.GetValueOrDefault(node.Noun.NodeId)?.Place is { } known) return known;
            return assume && !_discourse.Mentions.Any(m => m.Id == node.Id && (m.Person || m.Gender is "masculine" or "feminine"));
        }

        private static RefNode? Node(Clause clause, RgNoun noun) =>
            clause.Resolved.TryGetValue(noun, out var r) ? new RefNode(r.Id, r.Name, r.Scope, noun) : null;

        private static string Placeholders(string type, Clause clause, Match match, RefNode from, RefNode to)
        {
            if (!type.Contains('{')) return type;
            var verb = clause.Tree.Verbs.FirstOrDefault()?.Lemma ?? "do";
            var adjective = (to.Adjective ?? from.Adjective ?? match.Adjectives.FirstOrDefault())?.Lemma ?? "";
            var prep = to.Prep ?? match.Preps.FirstOrDefault()?.Preposition ?? "";
            return type.Replace("{verb}", verb.ToUpperInvariant()).Replace("{adjective}", adjective).Replace("{prep}", prep.ToUpperInvariant().Replace(' ', '_'));
        }

        private static string Compose(IEnumerable<string> outerToInner, string type)
        {
            var wrappers = new List<string>();
            foreach (var w in outerToInner)
            {
                if (wrappers.Count == 0 || wrappers[^1] != w) wrappers.Add(w);
            }
            for (var i = wrappers.Count - 1; i >= 0; i--) type = $"{wrappers[i]}({type})";
            return type;
        }

        // ------------------------------------------------------------------ story

        private void BuildStory(Clause clause)
        {
            var tree = clause.Tree;
            var story = clause.Story;
            var storyNode = StoryNode(story);
            var verb = tree.Verbs[0];
            var meta = new Dictionary<string, string> { ["prime"] = story.Prime, ["mood"] = clause.Mood };
            if (story.Operators.Count > 0) meta["operators"] = string.Join(",", story.Operators);
            if (verb.Negated) meta["polarity"] = "negative";

            void Role(string role, RefNode node, Dictionary<string, string>? extra = null)
            {
                if (!story.Roles.TryGetValue(role, out var ids)) story.Roles[role] = ids = new List<string>();
                if (!ids.Contains(node.Id)) ids.Add(node.Id);
                Emit(clause, role, storyNode, node, "story_instance", "", 0, Array.Empty<string>(), node.Noun?.NodeId, extra);
            }

            Role("EVENT", Literal(verb.Lemma), meta);
            foreach (var n in ResolveRef("subject", clause, new Match())) Role(verb.Voice == "passive" && tree.Subjects.Count == 0 ? "OBJECT" : "ACTOR", n);
            foreach (var n in ResolveRef("object", clause, new Match())) Role("OBJECT", n);
            foreach (var n in ResolveRef("indirect_object", clause, new Match())) Role("RECIPIENT", n);
            foreach (var n in ResolveRef("complement", clause, new Match())) Role("ATTRIBUTE", n);
            foreach (var a in tree.Complements.Where(c => c.IsAdjective)) Role("ATTRIBUTE", Literal(a.Lemma));
            foreach (var prep in tree.Prepositions.Where(p => p.Object != null))
            {
                var node = Node(clause, prep.Object!);
                if (node == null) continue;
                var role = PrepositionRoles.TryGetValue(prep.Preposition, out var r) ? r : "LOCATION";
                Role(role, node, new Dictionary<string, string> { ["preposition"] = prep.Preposition });
                if (role == "LOCATION" && story.Location == null) story.Location = new LocationChunk { Value = node.Id, Relation = prep.Preposition };
            }
            foreach (var time in tree.Times)
            {
                Role("TIME", Literal(time.Key), new Dictionary<string, string> { ["timeRelation"] = time.Relation });
                story.Time ??= new TimeChunk { Value = time.Key, Relation = time.Relation };
            }
            story.Time ??= new TimeChunk
            {
                Value = verb.Tense,
                Relation = verb.Tense switch { "past" => "before", "future" => "after", _ => "now" }
            };
            foreach (var (child, childStory) in clause.Children.Where(c => c.Clause.Relation is "ccomp" or "xcomp"))
                Role("CONTENT", StoryNode(childStory));
        }

        // ------------------------------------------------------------------ emit

        private void Emit(Clause clause, string type, RefNode from, RefNode to, string scriptId, string prime, int actionIndex,
            IEnumerable<string> wrappers, string? rgNodeId, Dictionary<string, string>? metadata = null, FactTime? when = null)
        {
            if (from.Id == to.Id) return;
            var key = $"{from.Id}|{type}|{to.Id}";
            if (_emitted.TryGetValue(key, out var existing))
            {
                // Same fact from another script: one triple, both scripts on record
                if (existing.Provenance.ScriptId != scriptId)
                {
                    var also = existing.Metadata.TryGetValue("alsoScripts", out var list) ? list.Split(',').ToList() : new List<string>();
                    if (!also.Contains(scriptId)) also.Add(scriptId);
                    existing.Metadata["alsoScripts"] = string.Join(",", also);
                }
                // "Dustin sold his car": the phrase only says it was his; the sale says until when
                if (existing.Provenance.When?.Relation == FactTime.Undated && when?.Relation != FactTime.Undated) existing.Provenance.When = when;
                return;
            }

            var triple = new TripleFact
            {
                Type = type,
                Subject = from.Name,
                SubjectId = from.Id,
                SubjectScope = from.Scope,
                Object = to.Name,
                ObjectId = to.Id,
                ObjectScope = to.Scope,
                Metadata = metadata != null ? new Dictionary<string, string>(metadata) : new Dictionary<string, string>(),
                Provenance = new ProvenanceInfo
                {
                    ScriptId = scriptId,
                    RuleId = $"{scriptId}#{actionIndex}",
                    SentenceId = SentenceId,
                    RgNodeId = rgNodeId ?? string.Empty,
                    ParseNodeId = clause.Story.InstanceId,
                    Timestamp = _engine._clock.UtcNow,
                    When = when
                }
            };
            triple.Metadata["script"] = scriptId;
            if (prime.Length > 0) triple.Metadata["prime"] = prime;
            if (wrappers.Any())
            {
                triple.Metadata["operators"] = string.Join(",", wrappers.Distinct());
                var operatorScripts = wrappers.Where(_operatorScripts.ContainsKey).SelectMany(w => _operatorScripts[w]).Distinct().ToList();
                if (operatorScripts.Count > 0) triple.Metadata["operatorScripts"] = string.Join(",", operatorScripts);
            }
            _result.Triples.Add(triple);
            _emitted[key] = triple;
            if (!triple.IsStoryEdge) clause.Story.Facts.Add(key);
        }
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrimeForge;

/// <summary>
/// Finds who a name means, and corrects it when a person says otherwise.
///   - nobody is called that yet: someone new;
///   - "another Dustin": someone new;
///   - one is known: that one, marked as an assumption, unless the description ("my brother Dustin") tells of someone else;
///   - several are known: the description decides, then what the conversation is about (focus). Only a clear lead decides;
///     otherwise the choice stays open and a person is asked.
/// How often somebody is mentioned overall never decides: the best known Dustin would soon be every Dustin.
/// </summary>
public class IdentityService
{
    private const double ClearLead = 0.5;
    private const int MostOptions = 6;

    /// <summary>For so many sentences a name goes on meaning whom it last meant.</summary>
    private const int CarriesOn = 3;

    private readonly ISemanticEdgeRepository _memory;
    private readonly ISemanticGraphService _graph;
    private readonly DiscourseStore _discourses;
    private readonly InterpretationStore _interpretations;

    public IdentityService(ISemanticEdgeRepository memory, ISemanticGraphService graph, DiscourseStore discourses, InterpretationStore interpretations)
    {
        _memory = memory;
        _graph = graph;
        _discourses = discourses;
        _interpretations = interpretations;
    }

    // ------------------------------------------------------------------ who is meant

    private sealed record Clue(string NodeId, string Relation, string Text);

    private sealed record Mention(RgNoun Noun, List<Clue> Description, bool Contrast);

    /// <summary>Decides every name in the sentence, by the noun that carries it.</summary>
    public async Task<Dictionary<string, NameDecision>> DecideAsync(RgTreeDto tree, DiscourseContext discourse)
    {
        var decisions = new Dictionary<string, NameDecision>(StringComparer.Ordinal);
        var mentions = Names(tree).Where(n => n.NodeId.Length > 0 && !n.IsPlural).DistinctBy(n => n.NodeId).Select(n => Describe(n, discourse)).ToList();
        foreach (var named in mentions.GroupBy(m => m.Noun.Lemma, StringComparer.Ordinal))
        {
            // "Dustin said that Dustin is tired": one Dustin, described wherever the sentence does
            NameDecision? shared = null;
            foreach (var mention in named.OrderByDescending(m => m.Description.Count))
            {
                if (!mention.Contrast && mention.Description.Count == 0 && shared != null)
                {
                    decisions[mention.Noun.NodeId] = shared;
                    continue;
                }
                var others = mentions.Where(m => m.Noun.Lemma != mention.Noun.Lemma).Select(m => m.Noun.Lemma).Distinct().ToList();
                var decision = await DecideAsync(mention, others, discourse, asking: tree.Mood == "interrogative");
                decision.Place = await PlaceOrPersonAsync(decision.Id);
                decisions[mention.Noun.NodeId] = decision;
                if (!mention.Contrast) shared ??= decision;
            }
        }
        return decisions;
    }

    private async Task<NameDecision> DecideAsync(Mention mention, List<string> others, DiscourseContext discourse, bool asking)
    {
        var name = mention.Noun.Lemma;
        NameDecision Someone(string id, string? rule = null, IEnumerable<ChoiceOption>? options = null, bool assumed = false) => new()
        {
            Id = id,
            Choice = rule == null ? null : new Choice
            {
                Id = $"name:{mention.Noun.NodeId}", Kind = ChoiceKinds.Name, Words = name, Chosen = id, Status = ChoiceStatuses.Rule, Rule = rule, Assumed = assumed,
                Options = options?.ToList() ?? new List<ChoiceOption>()
            }
        };

        NameDecision New(string rule)
        {
            var id = discourse.NextReferentId(name);
            return Someone(id, rule, new[] { Other(name, id) });
        }

        if (mention.Contrast) return New($"“another {name}” is someone new");
        if (discourse.NameBindings.TryGetValue(name, out var bound)) return Someone(bound);

        var spoken = discourse.Mentions.Where(m => m.Proper && string.Equals(m.Name, name, StringComparison.Ordinal)).ToList();
        var known = await Identities.NamedAsync(_memory, name);
        var candidates = known.Select(n => n.Id).Union(spoken.Select(m => m.Id), StringComparer.Ordinal).ToList();
        // Entries that were withdrawn or joined to another have nothing left to be known by
        if (candidates.Count is > 1 and <= 12)
        {
            var alive = new List<string>();
            foreach (var id in candidates)
                if (spoken.Any(m => m.Id == id) || (await _memory.GetEdgesForNodeAsync(id)).Any(Identities.Tells)) alive.Add(id);
            if (alive.Count > 0) candidates = alive;
        }
        if (candidates.Count == 0) return Someone(SemanticNode.BuildId(name));

        // Still unsettled whom the name meant a moment ago: it means the same one now
        var latest = spoken.LastOrDefault();
        if (mention.Description.Count == 0 && latest is { OpenIn: { } key } && latest.Alternatives.Any(id => spoken.Any(m => m.Id == id)))
        {
            // (only others of this name: a "he" that was John or Bill does not make John's name doubtful)
            var ids = latest.Alternatives.Where(id => spoken.Any(m => m.Id == id)).Prepend(latest.Id).ToList();
            var decision = await OpenAsync(mention, ids, spoken, discourse, withNew: false, "it means whom it meant before");
            decision.Choice!.Follows = key;
            return decision;
        }

        var self = mention.Description.Where(c => c.Relation == "of").Select(c => c.NodeId).ToHashSet(StringComparer.Ordinal);
        candidates.RemoveAll(self.Contains); // "my brother Dustin", said by Dustin
        if (candidates.Count == 0) return New("nobody is their own relation");

        var fits = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var clue in mention.Description)
            foreach (var id in await LinkedAsync(clue, discourse)) fits[id] = fits.GetValueOrDefault(id) + 1;
        var described = candidates.Where(id => mention.Description.Count > 0 && fits.GetValueOrDefault(id) == mention.Description.Count).ToList();

        if (candidates.Count == 1)
        {
            var only = candidates[0];
            if (described.Count == 1 || !await DoubtAsync(only, mention, discourse))
                return spoken.Count > 0 || await IsPlaceAsync(only) || mention.Description.Count > 0 && described.Count == 1 ? Someone(only)
                    : Someone(only, $"the only {name} known", new[] { await OptionAsync(only, name, spoken) }, assumed: true);
            return asking ? Someone(only) : await OpenAsync(mention, candidates, spoken, discourse, withNew: true,
                $"no {name} is known to be “{string.Join(" ", mention.Description.Select(c => c.Text))}”");
        }

        var pool = described.Count > 0 ? described : candidates;
        if (pool.Count == 1)
            return Someone(pool[0], $"the one who is “{string.Join(" ", mention.Description.Select(c => c.Text))}”", new[] { await OptionAsync(pool[0], name, spoken) });

        var scores = await ScoreAsync(pool, others, discourse);
        var ranked = pool.OrderByDescending(id => scores[id]).ThenBy(id => id, StringComparer.Ordinal).ToList();
        var unknownDescription = mention.Description.Count > 0 && described.Count == 0;
        if (!unknownDescription && scores[ranked[0]] - scores[ranked[1]] >= ClearLead)
            return Someone(ranked[0], "the one this is about", await OptionsAsync(ranked.Take(MostOptions), name, spoken));
        return await OpenAsync(mention, ranked.Take(MostOptions).ToList(), spoken, discourse, withNew: !asking,
            unknownDescription ? $"no {name} is known to be that" : "none of them is clearly the one this is about");
    }

    private async Task<bool?> PlaceOrPersonAsync(string id) => await IsPlaceAsync(id) ? true
        : (await _memory.GetEdgesForNodeAsync(id)).Any(e => e.ToNodeId == id && e.Type == "ACTOR" || e.FromNodeId == id && IsPerson(new SaidFact(id, e.Type, e.ToNodeId))) ? false : null;

    /// <summary>Somewhere things are: one Rome is taken for granted without remark.</summary>
    private async Task<bool> IsPlaceAsync(string id) =>
        (await _memory.GetEdgesForNodeAsync(id)).Any(e => e.ToNodeId == id && (e.Type is "BE_SOMEWHERE" or "INSIDE") && Identities.Said(e));

    /// <summary>
    /// How near each candidate is to what is being talked about. Focus is asked what it is linked to, rather than every
    /// candidate what it is linked to, so a thousand people with one name cost no more than two.
    /// </summary>
    private async Task<Dictionary<string, double>> ScoreAsync(List<string> candidates, List<string> others, DiscourseContext discourse)
    {
        var scores = candidates.ToDictionary(id => id, id => 0.3 * discourse.Focus.Of(id), StringComparer.Ordinal);
        var recent = candidates.Select(id => discourse.Focus.Find(id)).Where(s => s != null && discourse.SentenceCount - s.LastSentence <= CarriesOn).ToList();
        if (recent.Count > 0)
        {
            var last = recent.Max(s => s!.LastSentence);
            if (recent.Count(s => s!.LastSentence == last) == 1) scores[recent.Single(s => s!.LastSentence == last)!.Id] += 1.0;
        }

        var near = discourse.Focus.Slots.Where(s => !scores.ContainsKey(s.Id)).ToDictionary(s => s.Id, s => 0.5 * Math.Min(1, s.Activation), StringComparer.Ordinal);
        foreach (var other in others)
        {
            // Someone or something named in the same sentence is in focus as it is read
            var ids = discourse.Mentions.Where(m => m.Proper && m.Name == other).Select(m => m.Id).DefaultIfEmpty(SemanticNode.BuildId(other)).ToList();
            near[ids[^1]] = 0.7;
        }
        foreach (var (id, weight) in near.OrderBy(n => n.Key, StringComparer.Ordinal))
            foreach (var linked in await LinkedAsync(new Clue(id, "near", string.Empty), discourse))
                if (scores.ContainsKey(linked)) scores[linked] += weight;
        return scores;
    }

    private async Task<HashSet<string>> LinkedAsync(Clue clue, DiscourseContext discourse)
    {
        var linked = new HashSet<string>(StringComparer.Ordinal);
        void See(string from, string type, string to)
        {
            if (clue.Relation == "is") { if (type == "IS" && to == clue.NodeId) linked.Add(from); }
            else if (clue.Relation == "of") { if (type == "HAS" && from == clue.NodeId) linked.Add(to); }
            else if (from == clue.NodeId) linked.Add(to);
            else if (to == clue.NodeId) linked.Add(from);
        }
        foreach (var edge in (await _memory.GetEdgesForNodeAsync(clue.NodeId)).Where(Identities.Said)) See(edge.FromNodeId, edge.Type, edge.ToNodeId);
        foreach (var fact in discourse.Said) See(fact.From, fact.Type, fact.To);
        return linked;
    }

    /// <summary>
    /// The description is not only news about the one known but says something else than what is known: another
    /// profession or relation, somebody else's brother, another place.
    /// </summary>
    private async Task<bool> DoubtAsync(string id, Mention mention, DiscourseContext discourse)
    {
        if (mention.Description.Count == 0) return false;
        var facts = (await _memory.GetEdgesForNodeAsync(id)).Where(Identities.Said).Select(e => new SaidFact(e.FromNodeId, e.Type, e.ToNodeId))
            .Concat(discourse.Said.Where(f => f.From == id || f.To == id)).ToList();
        bool Differs(string relation, IEnumerable<string> known)
        {
            var told = mention.Description.Where(c => c.Relation == relation).Select(c => c.NodeId).ToList();
            var has = known.ToHashSet(StringComparer.Ordinal);
            return told.Count > 0 && has.Count > 0 && !told.Any(has.Contains);
        }
        return Differs("is", facts.Where(f => f.From == id && f.Type == "IS" && !Identities.Broad.Contains(f.To)).Select(f => f.To))
            || Differs("of", facts.Where(f => f.To == id && f.Type == "HAS").Select(f => f.From))
            || Differs("from", facts.Where(f => f.From == id && f.Type is "BE_SOMEWHERE" or "INSIDE").Select(f => f.To));
    }

    private async Task<NameDecision> OpenAsync(Mention mention, List<string> ids, List<DiscourseReferent> spoken, DiscourseContext discourse, bool withNew, string rule)
    {
        var options = await OptionsAsync(ids, mention.Noun.Lemma, spoken);
        if (withNew) options.Add(Other(mention.Noun.Lemma, discourse.NextReferentId(mention.Noun.Lemma)));
        return new NameDecision
        {
            Id = ids[0],
            Choice = new Choice { Id = $"name:{mention.Noun.NodeId}", Kind = ChoiceKinds.Name, Words = mention.Noun.Lemma, Chosen = ids[0], Rule = rule, Options = options }
        };
    }

    private static ChoiceOption Other(string name, string id) => new() { Id = id, Text = $"another {name}" };

    private async Task<List<ChoiceOption>> OptionsAsync(IEnumerable<string> ids, string name, List<DiscourseReferent> spoken)
    {
        var options = new List<ChoiceOption>();
        foreach (var id in ids) options.Add(await OptionAsync(id, name, spoken));
        return options;
    }

    private async Task<ChoiceOption> OptionAsync(string id, string name, List<DiscourseReferent> spoken)
    {
        var details = await Identities.DetailsAsync(_memory, id);
        return new ChoiceOption { Id = id, Text = details.Length > 0 ? $"{name} ({details})" : spoken.LastOrDefault(m => m.Id == id)?.Label ?? $"the {name} already mentioned" };
    }

    private static Mention Describe(RgNoun noun, DiscourseContext discourse)
    {
        var clues = new List<Clue>();
        if (noun.Appositive is { IsProperNoun: false } kind && !Identities.Broad.Contains(kind.Lemma)) clues.Add(new Clue(SemanticNode.BuildId(kind.Lemma), "is", kind.Text));
        if (noun.Possessor is { } owner)
        {
            var id = owner.Deixis == "speaker" ? discourse.SpeakerId : owner.Deixis == "addressee" ? discourse.AddresseeId
                : owner.IsProperNoun ? discourse.Mentions.LastOrDefault(m => m.Proper && m.Name == owner.Lemma)?.Id ?? SemanticNode.BuildId(owner.Lemma) : null;
            if (id != null) clues.Insert(0, new Clue(id, "of", owner.IsPronoun ? owner.Text.ToLowerInvariant() : $"{owner.Text}'s"));
        }
        foreach (var from in noun.Prepositions.Where(p => p.Preposition is "from" or "in" && p.Object is { IsProperNoun: true }))
            clues.Add(new Clue(SemanticNode.BuildId(from.Object!.Lemma), "from", $"{from.Preposition} {from.Object.Text}"));
        return new Mention(noun, clues, noun.Quantifier == "OTHER" || noun.Modifiers.Any(m => m.Text.ToLowerInvariant() is "different" or "other"));
    }

    private static IEnumerable<RgNoun> Names(RgTreeDto tree)
    {
        static IEnumerable<RgNoun> Within(RgNoun noun) => new[] { noun }
            .Concat(noun.Possessor is { } p ? Within(p) : Enumerable.Empty<RgNoun>())
            .Concat(noun.Appositive is { } a ? Within(a) : Enumerable.Empty<RgNoun>())
            .Concat(noun.Prepositions.Where(x => x.Object != null).SelectMany(x => Within(x.Object!)));
        return tree.Subjects.Concat(tree.DirectObjects).Concat(tree.IndirectObjects).Concat(tree.Complements)
            .Concat(tree.Prepositions.Where(p => p.Object != null).Select(p => p.Object!))
            .SelectMany(Within).Where(n => n.IsProperNoun && n.WhWord == null)
            .Concat(tree.Clauses.SelectMany(c => Names(c.Tree)));
    }

    // ------------------------------------------------------------------ documents

    /// <summary>
    /// Before a document is stored: whom its names mean. Two documents that both say "Dustin" are no proof of one person, so
    /// a person's name is joined to somebody known only when two things said of them agree, or it is the same article read
    /// again. Places and other things keep one entry per name: there is one Antarctica.
    /// </summary>
    public async Task BindAsync(DiscourseContext document, DiscourseContext rehearsal, string title, string sourceId)
    {
        foreach (var name in rehearsal.Mentions.Where(m => m.Proper).Select(m => m.Name).Distinct(StringComparer.Ordinal).ToList())
        {
            var known = await Identities.NamedAsync(_memory, name);
            if (known.Count == 0) continue;
            var ids = rehearsal.Mentions.Where(m => m.Proper && m.Name == name).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
            var said = rehearsal.Said.Where(f => ids.Contains(f.From) || ids.Contains(f.To)).ToList();
            var person = rehearsal.Mentions.Any(m => ids.Contains(m.Id) && m.Person) || said.Any(f => ids.Contains(f.From) && IsPerson(f));

            (string Id, int Agree)? best = null;
            foreach (var node in known.Take(200))
            {
                var edges = (await _memory.GetEdgesForNodeAsync(node.Id)).Where(Identities.Said).ToList();
                if (edges.Count == 0) continue;
                person |= edges.Any(e => e.FromNodeId == node.Id && IsPerson(new SaidFact(e.FromNodeId, e.Type, e.ToNodeId)));
                var agree = said.Count(f => edges.Any(e => e.Type == f.Type
                    && (ids.Contains(f.From) ? e.FromNodeId == node.Id && e.ToNodeId == f.To : e.ToNodeId == node.Id && e.FromNodeId == f.From)));
                if (title.Contains(name, StringComparison.OrdinalIgnoreCase)
                    && edges.Any(e => e.Sources.Any(s => s.SourceId == sourceId && s.Provenance?.DocumentTitle == title))) agree += 2;
                if (best == null || agree > best.Value.Agree) best = (node.Id, agree);
            }
            if (best == null) continue;
            document.NameBindings[name] = !person || best.Value.Agree >= 2 ? best.Value.Id : document.NextReferentId(name);
        }
    }

    private static bool IsPerson(SaidFact fact) => fact.Type == "IS" && Lexicon.InNounClass(fact.To, "person");

    // ------------------------------------------------------------------ corrections

    /// <summary>Everyone who goes by the name.</summary>
    public async Task<List<NamedEntity>> ListAsync(string name)
    {
        var result = new List<NamedEntity>();
        foreach (var node in await Identities.NamedAsync(_memory, name))
        {
            var edges = (await _memory.GetEdgesForNodeAsync(node.Id)).Where(Identities.Tells).ToList();
            if (edges.Count == 0) continue;
            result.Add(new NamedEntity
            {
                Id = node.Id, Name = name, Details = await Identities.DetailsAsync(_memory, node.Id), Facts = edges.Count(e => !e.FromNodeId.StartsWith("story:", StringComparison.Ordinal)),
                JoinedFrom = edges.SelectMany(e => e.Sources).Select(s => s.Provenance?.JoinedFrom).OfType<string>().Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList()
            });
        }
        return result;
    }

    /// <summary>
    /// "That is somebody else": what this conversation or document said from that sentence on moves to an entry of its own.
    /// Works on what was mixed up long ago too, a sentence at a time.
    /// </summary>
    public async Task<NamedEntity> SplitAsync(string entityId, string sentenceId, string by)
    {
        var node = await _memory.GetNodeAsync(entityId) ?? throw new ArgumentException($"Nobody is known as '{entityId}'.");
        if (Regex.Match(sentenceId, @"^(.*)\.s(\d+)$") is not { Success: true } from) throw new ArgumentException($"'{sentenceId}' is not a sentence.");
        var (discourse, number) = (from.Groups[1].Value, int.Parse(from.Groups[2].Value));
        bool FromThere(string? id) => id != null && Regex.Match(id, @"^(.*)\.s(\d+)$") is { Success: true } m && m.Groups[1].Value == discourse && int.Parse(m.Groups[2].Value) >= number;

        var name = Identities.IsName(node.Name) ? node.Name : char.ToUpperInvariant(node.Name[0]) + node.Name[1..];
        var other = new SemanticNode { Id = $"{SemanticNode.BuildId(name)}#{sentenceId}", Name = name, Scope = EdgeScope.Instance };
        if (other.Id == entityId) throw new ArgumentException("This one was already set apart there.");
        if (await MoveAsync(entityId, other, s => FromThere(s.Provenance?.SentenceId), p => p.ChosenBy = by) == 0)
            throw new ArgumentException("Nothing is remembered about them from that sentence on.");

        foreach (var open in _interpretations.All().Where(i => FromThere(i.Id)))
        {
            Rename(open, entityId, other.Id);
            _interpretations.Save(open);
        }
        _discourses.ByDiscourseId(discourse)?.Rename(entityId, other.Id);
        return (await ListAsync(name)).First(e => e.Id == other.Id);
    }

    /// <summary>"That is the same one": everything said of the other is said of this one too, marked so that it can be undone.</summary>
    public async Task<NamedEntity> JoinAsync(string keepId, string otherId, string by)
    {
        var (keep, other) = (await _memory.GetNodeAsync(keepId), await _memory.GetNodeAsync(otherId));
        if (keep == null || other == null || keepId == otherId) throw new ArgumentException("Two different entries are needed.");
        if (!string.Equals(keep.Name, other.Name, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"“{keep.Name}” and “{other.Name}” are different names.");
        // "Dustin met another Dustin": two parts in one event, or a fact about the pair, take two
        var (his, theirs) = (await PartnersAsync(keepId), await PartnersAsync(otherId));
        if (theirs.Contains(keepId) || his.Overlaps(theirs.Where(IsEvent)))
            throw new ArgumentException($"Memory holds something the two {keep.Name}s did or are to each other, so they cannot be one. Correct that first.");
        await MoveAsync(otherId, keep, _ => true, p => (p.JoinedFrom, p.ChosenBy) = (p.JoinedFrom ?? otherId, by));
        foreach (var open in _interpretations.All())
        {
            Rename(open, otherId, keepId);
            _interpretations.Save(open);
        }
        _discourses.Each(d => d.Rename(otherId, keepId));
        return (await ListAsync(keep.Name)).First(e => e.Id == keepId);
    }

    private async Task<HashSet<string>> PartnersAsync(string id) => (await _memory.GetEdgesForNodeAsync(id)).Where(Identities.Tells)
        .Select(e => e.FromNodeId == id ? e.ToNodeId : e.FromNodeId).ToHashSet(StringComparer.Ordinal);

    private static bool IsEvent(string id) => id.StartsWith("story:", StringComparison.Ordinal);

    /// <summary>Undoes a join: what was the other's goes back to them.</summary>
    public async Task<NamedEntity> SeparateAsync(string keepId, string otherId, string by)
    {
        var other = await _memory.GetNodeAsync(otherId) ?? throw new ArgumentException($"Nobody is known as '{otherId}'.");
        if (await MoveAsync(keepId, other, s => s.Provenance?.JoinedFrom == otherId, p => (p.JoinedFrom, p.ChosenBy) = (null, by)) == 0)
            throw new ArgumentException("These two were not joined.");
        return (await ListAsync(other.Name)).First(e => e.Id == otherId);
    }

    /// <summary>Moves what some sources said from one entry to another. Each keeps its sentence and the time it was said.</summary>
    private async Task<int> MoveAsync(string fromId, SemanticNode to, Func<EdgeSource, bool> which, Action<ProvenanceInfo> stamp)
    {
        var moved = 0;
        foreach (var edge in await _memory.GetEdgesForNodeAsync(fromId))
        {
            var going = edge.Sources.Where(s => s.SourceId != SemanticGraphService.LexiconSourceId && which(s)).ToList();
            var otherEnd = edge.FromNodeId == fromId ? edge.ToNodeId : edge.FromNodeId;
            if (going.Count == 0 || otherEnd == to.Id) continue;
            var other = await _memory.GetNodeAsync(otherEnd) ?? new SemanticNode { Id = otherEnd, Name = otherEnd };
            foreach (var source in going)
            {
                var copy = JsonSerializer.Deserialize<EdgeSource>(JsonSerializer.Serialize(source))!;
                stamp(copy.Provenance ??= new ProvenanceInfo());
                await _graph.AssertEdgeAsync(edge.FromNodeId == fromId ? to : other, edge.ToNodeId == fromId ? to : other, edge.Type, copy, new Dictionary<string, string>(edge.Metadata));
                moved++;
            }
            var staying = edge.Sources.Except(going).ToList();
            if (staying.Count == 0) await _memory.DeleteEdgeAsync(edge.Id);
            else await _memory.ReviseAsync(edge.Id, staying, edge.Metadata);
        }
        return moved;
    }

    private static void Rename(Interpretation open, string from, string to)
    {
        foreach (var fact in open.Variants.SelectMany(v => v.Facts))
        {
            if (fact.ResolvedSubjectId == from) fact.SubjectId = to;
            if (fact.ResolvedObjectId == from) fact.ObjectId = to;
        }
        foreach (var choice in open.Choices)
        {
            foreach (var option in choice.Options.Where(o => o.Id == from)) option.Id = to;
            choice.Options = choice.Options.DistinctBy(o => o.Id).ToList();
            if (choice.Chosen == from) choice.Chosen = to;
        }
        foreach (var variant in open.Variants)
            foreach (var key in variant.Selection.Where(s => s.Value == from).Select(s => s.Key).ToList()) variant.Selection[key] = to;
        open.Written = open.Written.Select(id => string.Join('|', id.Split('|').Select(part => part == from ? to : part))).ToList();
    }
}

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace PrimeForge.Tests.Demonstration;

/// <summary>
/// docs/demonstration.md, checked: every sentence in it is read by the real pipeline here, every answer is the real
/// answer, and the document must say exactly that. To rewrite it after an intended change, run the tests once with
/// PRIMEFORGE_WRITE_DEMO=1 and review the diff.
/// </summary>
public class DemonstrationTests
{
    /// <param name="Verdict">What a careful reader would answer; for a wh-question, the answer itself.</param>
    /// <param name="Refuses">The point is that the system does not infer it.</param>
    private sealed record Ask(string Question, string Verdict, bool Refuses = false);

    private sealed record Case(string Kind, string Sentence, string Interpretation, Ask[] Asks, string[]? Before = null, string? Gap = null);

    private static readonly Case[] Cases =
    {
        new("Simple declarative", "Sundance is a dog.", "\"is a\" with a noun puts the subject in a kind.",
            new Ask[] { new("Is Sundance a dog?", "yes"), new("Is Sundance an animal?", "yes"), new("Is Sundance a cat?", "unknown", true) },
            new[] { "Dogs are animals." }),
        new("Entity description", "Dustin has a big brown dog named Rex.",
            "\"named Rex\" and \"a dog\" are one individual, Rex; big and brown describe him, and not dogs in general.",
            new Ask[] { new("What color is Rex?", "brown"), new("Does Dustin have a dog?", "yes"), new("Are dogs brown?", "unknown", true) }),
        new("Possession", "Dustin's car is red.", "The possessive says whose car it is; the claim is its color.",
            new Ask[] { new("Does Dustin have a car?", "yes"), new("What color is Dustin's car?", "red"), new("Is Dustin red?", "unknown", true) }),
        new("Relationship", "My brother John owns a red truck.", "\"My brother\" describes John. The speaker (alice) is \"I\".",
            new Ask[] { new("Who owns the truck?", "John"), new("Is John a brother?", "yes"), new("Who is John's brother?", "unknown", true) },
            Gap: "\"Brother\" is read as a kind John belongs to, plus a possession between the speaker and John. That he is *the speaker's* brother, and so the speaker his sibling, is not represented (evolution plan, milestone 5)."),
        new("Action", "Dustin gave the book to Maria.", "Giving happened, so the state of having changed hands.",
            new Ask[] { new("Who gave the book to Maria?", "Dustin"), new("Does Maria have the book?", "yes"), new("Does Dustin have the book?", "no"), new("Did Dustin have the book?", "yes") }),
        new("Event with a time", "Dustin sold his blue car to Maria yesterday.",
            "\"His\" is Dustin. The sale ended his having the car and began hers; \"yesterday\" is counted from the day it was said.",
            new Ask[] { new("Does Dustin own the car?", "no"), new("Did Dustin own the car?", "yes"), new("Who owns the car?", "Maria"), new("When did Dustin sell the car?", "yesterday"), new("Does Dustin own a car?", "unknown", true) }),
        new("Event with a direction", "John moved to Texas.", "\"To\" with a verb of motion is where the motion went.",
            new Ask[] { new("Where did John move?", "Texas"), new("Did John move?", "yes"), new("Where is John?", "Texas"), new("Is John in Ohio?", "unknown", true), new("Was John in Ohio?", "yes"), new("Where was John before?", "Ohio") },
            new[] { "John is in Ohio." }),
        new("Simple negation", "Dustin does not have a cat.", "NOT applies to the claim itself; it is a fact of its own, not an attribute of another.",
            new Ask[] { new("Does Dustin have a cat?", "no"), new("Does Dustin have a dog?", "unknown", true) }),
        new("Negated event", "John did not sell the truck.", "An event that did not happen changes nothing.",
            new Ask[] { new("Did John sell the truck?", "no"), new("Does John own the truck?", "yes") }, new[] { "John owns a truck." }),
        new("Negated proposition", "It is not true that Max owns a car.", "The denial falls on the clause inside.",
            new Ask[] { new("Does Max own a car?", "no") }),
        new("Double negation", "It is not true that Max does not own a car.", "The outer denial and the inner one cancel.",
            new Ask[] { new("Does Max own a car?", "yes") }),
        new("Belief", "Dustin believes that John is wealthy.", "What is believed is stored inside THINK, and never as a fact.",
            new Ask[] { new("Does Dustin believe that John is wealthy?", "yes"), new("Who believes that John is wealthy?", "Dustin"), new("Is John wealthy?", "unknown", true), new("Does Maria believe that John is wealthy?", "unknown", true) }),
        new("Knowledge", "Anna knows that Max owns a red car.", "Knowing asserts what is known: it is stored as a fact, and as what Anna knows.",
            new Ask[] { new("Does Max own a car?", "yes"), new("Does Anna know that Max owns a car?", "yes"), new("Does Maria know that Max owns a car?", "unknown", true) }),
        new("Negated knowledge", "Maria does not know that Rex is a dog.", "NOT applies to the knowing. That Rex is a dog is still taken for granted.",
            new Ask[] { new("Does Maria know that Rex is a dog?", "no"), new("Is Rex a dog?", "yes") }),
        new("Nested belief", "Anna thinks that Dustin believes that John is poor.", "Two minds, one inside the other. It says nothing certain about Dustin, and less about John.",
            new Ask[] { new("Does Anna think that Dustin believes that John is poor?", "yes"), new("Does Dustin believe that John is poor?", "unknown", true), new("Is John poor?", "unknown", true) }),
        new("Report", "Dustin told Maria that John is tired.", "What someone says is stored as said, with who said it to whom.",
            new Ask[] { new("Did Dustin tell Maria that John is tired?", "yes"), new("Is John tired?", "unknown", true), new("Does Maria know that John is tired?", "unknown", true) }),
        new("Attempt", "Dustin tried to buy a car.", "Trying is not doing: the buying is only what he was after.",
            new Ask[] { new("Did Dustin buy a car?", "unknown", true), new("Does Dustin own a car?", "unknown", true) }),
        new("Ambiguous attachment", "Dustin saw the man with the telescope.", "None yet. The telescope is what he saw with, or what the man has. The seeing is stored; the rest waits for someone to say.",
            new Ask[] { new("Did Dustin see the man?", "yes"), new("Does the man have the telescope?", "depends", true) }),
        new("Ambiguous pronoun", "Anna told Maria that she was tired.", "None yet. \"She\" could be Anna or Maria. That Anna told Maria something is stored; what she said waits. Even then it stays a report, not a fact.",
            new Ask[] { new("Is Anna tired?", "unknown", true), new("Was Maria tired?", "unknown", true) }),
        new("Ambiguous pronoun, stated", "He was happy.", "None yet. \"He\" could be John or Bill.",
            new Ask[] { new("Was John happy?", "depends", true), new("Did John meet Bill?", "yes") },
            new[] { "John met Bill." }),
        new("Shared name", "Another Dustin is a teacher.", "\"Another\" says it is someone else, so he gets an entry of his own.",
            new Ask[] { new("Is Dustin the doctor a teacher?", "unknown", true), new("Where does Dustin the doctor live?", "Ohio"), new("Does the teacher live in Ohio?", "unknown", true) },
            new[] { "Dustin is a doctor.", "Dustin lives in Ohio." }),
        new("Shared name, unsettled", "My brother Dustin lives in Texas.", "None yet. The only Dustin known is a doctor, and nothing says he is the speaker's brother. It could be him or another Dustin.",
            new Ask[] { new("Does Dustin the doctor live in Texas?", "depends", true) },
            new[] { "Dustin is a doctor." }),
        new("Temporal: past state", "Anna was happy.", "Past tense says it was so then, and nothing about now.",
            new Ask[] { new("Was Anna happy?", "yes"), new("Is Anna happy?", "unknown", true) }),
        new("Temporal: change", "John sold his truck.", "The new sentence ends what the earlier one said, without erasing it.",
            new Ask[] { new("Does John own the truck?", "no"), new("Did John own the truck?", "yes"), new("Who owned the truck?", "John"), new("What color is the truck?", "red"), new("Who owns the truck?", "unknown", true) },
            new[] { "My brother John owns a red truck.", "John moved to Texas." }),
        new("Temporal: no longer", "John no longer owns the truck.", "\"No longer\" says two things: not now, and so before.",
            new Ask[] { new("Does John own the truck?", "no"), new("Did John own the truck?", "yes") }),
        new("Temporal: future", "John will sell his truck.", "What is expected has not changed anything yet.",
            new Ask[] { new("Does John own the truck?", "yes") }),
        new("Conditional", "If it rains, the ground is wet.", "Both halves are wrapped in IF: neither is asserted.",
            new Ask[] { new("Is the ground wet?", "unknown", true), new("Does it rain?", "unknown", true) },
            Gap: "Told later that it rains, the system does not conclude that the ground is wet: it does not apply conditionals (milestone 6)."),
        new("Generic and exception", "Penguins cannot fly.", "Said of the kind. The more specific kind wins over the more general one.",
            new Ask[] { new("Can Pingu fly?", "no"), new("Can birds fly?", "yes") }, new[] { "Birds can fly. Penguins are birds. Pingu is a penguin." }),
        new("Contradiction", "John does not own the truck.", "Two plain statements disagree. Neither tells of a change, so neither wins.",
            new Ask[] { new("Does John own the truck?", "conflicting") }, new[] { "John owns the truck." })
    };

    [Fact]
    public async Task TheDocument_SaysWhatTheSystemDoes()
    {
        var document = await RenderAsync();
        var path = Path.Combine(RepositoryRoot(), "docs", "demonstration.md");
        if (Environment.GetEnvironmentVariable("PRIMEFORGE_WRITE_DEMO") == "1") File.WriteAllText(path, document);
        var written = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n');
        var actual = document.Split('\n');
        for (var i = 0; i < Math.Max(written.Length, actual.Length); i++)
        {
            var (w, a) = (written.ElementAtOrDefault(i), actual.ElementAtOrDefault(i));
            Assert.True(w == a, $"docs/demonstration.md line {i + 1} is out of date.\n  written: {w}\n  actual:  {a}\nIf the change is intended, run once with PRIMEFORGE_WRITE_DEMO=1.");
        }
    }

    public static IEnumerable<object[]> Numbers() => Enumerable.Range(0, Cases.Length).Select(i => new object[] { Cases[i].Kind, i });

    [Theory]
    [MemberData(nameof(Numbers))]
    public async Task EverySentence_IsAnsweredAsACarefulReaderWould(string kind, int index)
    {
        var c = Cases[index];
        var (graph, _, _, _) = await ReadAsync(c);
        foreach (var ask in c.Asks)
        {
            var answer = await graph.Ask(ask.Question);
            var said = answer.Verdict == Verdicts.Answered ? answer.Text : answer.Verdict;
            Assert.True(said == ask.Verdict, $"[{kind}] {c.Sentence}\n  {ask.Question} → expected {ask.Verdict}, got {said}: {answer.Text}");
        }
    }

    // ------------------------------------------------------------------ rendering

    private static async Task<(TestGraph Graph, SentenceReading Reading, List<SemanticEdge> Before, List<SemanticEdge> After)> ReadAsync(Case c)
    {
        var graph = new TestGraph();
        foreach (var sentence in c.Before ?? Array.Empty<string>())
        {
            await graph.Say(sentence);
            graph.Clock.Advance(TimeSpan.FromHours(1));
        }
        var before = graph.Repository.AllEdges().ToList();
        var reading = Assert.Single((await graph.Say(c.Sentence)).Sentences);
        return (graph, reading, before, graph.Repository.AllEdges().ToList());
    }

    private static async Task<string> RenderAsync()
    {
        var text = new StringBuilder();
        void Line(string line = "") => text.Append(line).Append('\n');

        Line("# Demonstration");
        Line();
        Line("What PrimeForge does with " + Cases.Length + " sentences, step by step. This file is produced by running them, and a test fails when it is out of date");
        Line("(`tests/PrimeForge.Tests/Demonstration/DemonstrationTests.cs`). Only the interpretation notes and the known gaps are written by hand.");
        Line();
        Line("How to read it:");
        Line();
        Line("- Each sentence starts with an empty memory, except for what is listed under **Said before**. The speaker is `alice`; the first sentence is said on 2026-01-01 at 00:00 UTC, and each later one an hour after.");
        Line("- A **prime** is one of the 65 basic meanings everything is built from (HAVE, KNOW, NOT, BEFORE...). A **Prime Script** is a rule that turns a grammatical pattern into primes. A **molecule** is a verb spelled out in primes: to *sell* is to have something until then and not since.");
        Line("- `HAS: {John, truck}` is one fact. Operators wrap it: `NOT(HAS)`, `THINK(HAS)`. `[until ...]` and `[since ...]` say when it held; `[undated]` means a phrase only identified something (\"John's truck\"), claiming no time.");
        Line("- `unknown` is an answer: nothing stored settles the question. **Refuses to infer** marks questions where a careless reader would have said more.");
        Line("- Confidence 0.70 is what one ordinary speaker's word is worth; answers resting on two separate sentences multiply.");
        Line();
        Line("| # | Kind | Sentence | Known gap |");
        Line("|---|------|----------|-----------|");
        for (var i = 0; i < Cases.Length; i++) Line($"| {i + 1} | {Cases[i].Kind} | {Cases[i].Sentence} | {(Cases[i].Gap == null ? "" : "yes")} |");

        for (var i = 0; i < Cases.Length; i++)
        {
            var c = Cases[i];
            var (graph, reading, before, after) = await ReadAsync(c);
            var facts = reading.Settled.Triples.Where(t => !t.IsStoryEdge && t.Metadata.GetValueOrDefault("lexical") != "true").ToList();
            Line();
            Line($"## {i + 1}. {c.Kind}");
            Line();
            if (c.Before != null) Line($"**Said before:** {string.Join(" ", c.Before)}\n");
            Line($"**Input:** {c.Sentence}");
            Line();
            Line("**RG Tree** (who does what, after grammar)");
            Line();
            Line("```text");
            foreach (var line in Tree(reading.RgTree, "")) Line(line);
            Line("```");
            Line();
            Line($"**Interpretation chosen:** {c.Interpretation}");
            var open = reading.Interpretation;
            foreach (var p in reading.Result.Pronouns.Where(p => open?.Choices.Any(o => o.Kind == ChoiceKinds.Pronoun && o.Words == p.Word.ToLowerInvariant()) != true)) Line($"- \"{p.Word}\" was taken as {p.Name} (rule: `{p.Resolution}`)");
            Line();
            if (open != null)
            {
                Line("**Readings kept open** (nothing here is stored until someone chooses)");
                Line();
                foreach (var v in open.Variants)
                    Line($"- If {open.Describe(v)}: {string.Join(", ", v.Facts.Where(f => f.Metadata.GetValueOrDefault("lexical") != "true").Select(f => $"`{f}`"))}");
                Line();
            }
            if (c.Gap != null) Line($"**Known gap:** {c.Gap}\n");
            Line($"**Scripts run:** {Code(facts.SelectMany(Scripts).Where(s => !s.StartsWith("molecule:")))}");
            Line();
            var primes = reading.Result.Stories.Select(s => s.Prime).Concat(facts.SelectMany(t => (t.Metadata.GetValueOrDefault("operators") ?? "").Split(',')))
                .Concat(facts.Where(t => !t.Provenance.ScriptId.StartsWith("molecule:")).Select(t => t.Metadata.GetValueOrDefault("prime") ?? ""));
            Line($"**Primes:** {Code(primes)}");
            Line();
            Line($"**Molecules:** {Code(facts.SelectMany(Scripts).Where(s => s.StartsWith("molecule:")).Select(s => s["molecule:".Length..]))}");
            Line();
            Line("**Representation and provenance**");
            Line();
            Line("| Fact | Holds | Read by | Clause |");
            Line("|------|-------|---------|--------|");
            foreach (var t in facts) Line($"| `{t}` | {t.Provenance.When?.ToString() ?? "as stated"} | `{t.Provenance.RuleId}` | `{t.Provenance.ParseNodeId}` |");
            foreach (var s in reading.Result.Stories.Where(s => s.Event.Length > 0))
                Line($"| event `{string.Join(" ", s.Operators.Append(s.Event))}`: {string.Join(", ", s.Roles.Where(r => r.Key != "EVENT" && (open == null || reading.Settled.Triples.Any(t => t.Type == r.Key && t.Subject == s.InstanceId || t.Type == r.Key && t.ResolvedSubjectId == s.InstanceId))).Select(r => $"{r.Key} {string.Join(" and ", r.Value)}"))} | {s.Tense} | `story_instance` | `{s.InstanceId}` |");
            Line();
            Line($"Every one of them is stored with its source (`alice`), the sentence, its id (`{reading.SentenceId}`) and the time it was said ({facts.Select(t => t.Provenance.Timestamp).FirstOrDefault(TestGraph.Start).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC).");
            Line();
            var known = before.ToDictionary(e => e.Id, e => e.Sources.Count);
            var added = after.Count(e => !known.ContainsKey(e.Id));
            var supported = after.Where(e => known.TryGetValue(e.Id, out var n) && e.Sources.Count > n && !e.Sources.All(s => s.SourceId == "lexicon")).ToList();
            Line($"**Graph changes:** {added} edges added, {supported.Count} existing edges given another assertion, {before.Count(e => after.All(a => a.Id != e.Id))} removed.");
            Line();
            Line("**Questions it can now answer**");
            Line();
            Line("| Question | Answer | Why |");
            Line("|----------|--------|-----|");
            foreach (var ask in c.Asks)
            {
                var answer = await graph.Ask(ask.Question);
                var said = answer.Verdict == Verdicts.Answered ? answer.Text : answer.Verdict;
                var why = answer.Verdict == Verdicts.Answered
                    ? string.Join("; ", answer.Evidence.Where(e => !e.FromNodeId.StartsWith("story:") || e.Note != null).Select(e => (e.Note ?? e.Line) + (e.When == null ? "" : $" ({e.When})")).Distinct())
                    : answer.Text;
                var confidence = answer.Confidence > 0 ? $" ({answer.Confidence.ToString("0.00", CultureInfo.InvariantCulture)})" : "";
                Line($"| {ask.Question} | **{said}**{confidence}{(ask.Refuses ? "<br>Refuses to infer" : "")} | {why.Replace("|", "\\|")} |");
            }
        }
        return text.ToString();
    }

    private static IEnumerable<string> Scripts(TripleFact t) => new[] { t.Provenance.ScriptId }
        .Concat((t.Metadata.GetValueOrDefault("alsoScripts") ?? "").Split(','))
        .Concat((t.Metadata.GetValueOrDefault("operatorScripts") ?? "").Split(','));

    private static string Code(IEnumerable<string> names)
    {
        var list = names.Where(n => n.Length > 0).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list.Select(n => $"`{n}`"));
    }

    private static IEnumerable<string> Tree(RgTreeDto tree, string indent)
    {
        var verb = tree.Verbs.FirstOrDefault();
        var marks = verb == null ? "" : string.Join(", ", new[] { verb.Tense, verb.Aspect == "simple" ? "" : verb.Aspect, verb.Voice == "passive" ? "passive" : "",
            verb.Ceased ? "no longer" : verb.Negated ? "negated" : "", verb.Modal ?? "" }.Where(m => m.Length > 0));
        yield return $"{indent}{(tree.Relation == "root" ? "clause" : tree.Relation)}{(tree.Marker == null ? "" : $" \"{tree.Marker}\"")}: {verb?.Lemma ?? "(no verb)"}{(marks.Length > 0 ? $" ({marks})" : "")}";
        foreach (var n in tree.Subjects) yield return $"{indent}  subject: {Noun(n)}";
        foreach (var n in tree.DirectObjects) yield return $"{indent}  object: {Noun(n)}";
        foreach (var n in tree.IndirectObjects) yield return $"{indent}  recipient: {Noun(n)}";
        foreach (var n in tree.Complements) yield return $"{indent}  complement: {(n.IsAdjective ? n.Text : Noun(n))}";
        foreach (var p in tree.Prepositions.Where(p => p.Object != null)) yield return $"{indent}  {p.Preposition}: {Noun(p.Object!)}";
        foreach (var t in tree.Times) yield return $"{indent}  time: {t.Text} ({t.Relation})";
        foreach (var child in tree.Clauses)
            foreach (var line in Tree(child.Tree, indent + "  ")) yield return line;
    }

    private static string Noun(RgNoun n)
    {
        var parts = new List<string>();
        if (n.Possessor != null) parts.Add($"of {Noun(n.Possessor)}");
        if (n.Determiner != null) parts.Add(n.Determiner);
        parts.AddRange(n.Modifiers.Where(m => m.Type == "adjective").Select(m => m.Text));
        if (n.Appositive != null) parts.Add($"described as {Noun(n.Appositive)}");
        parts.AddRange(n.Prepositions.Where(p => p.Object != null).Select(p => $"{p.Preposition} {Noun(p.Object!)}"));
        return n.Text + (parts.Count > 0 ? $" [{string.Join("; ", parts)}]" : "");
    }

    private static string RepositoryRoot([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", ".."));
}

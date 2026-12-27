using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>
/// Learning by reading vetted sources, and the ways a person keeps it honest: the reading gate, the library (one
/// witness per source, so repetition strengthens but only independent sources raise confidence), review verdicts
/// and authoring molecules.
/// </summary>
[Trait("Category", "Unit")]
public class LearningTests
{
    private sealed class Learning
    {
        public Learning(PrimeScriptRepository? scripts = null)
        {
            Graph = new TestGraph(scripts: scripts);
            Catalog = new SourceCatalog();
            Queue = new ReviewQueue(Graph.Clock);
            Library = new LibraryService(Graph.Reading, Graph.Answerer, Graph.Scripts, Catalog, Queue, Graph.Clock, Graph.Identity);
            Review = new ReviewService(Graph.Repository, Graph.Service, Graph.Sidecar, Queue, Catalog, Graph.Config, Graph.Clock);
        }

        public TestGraph Graph { get; }
        public SourceCatalog Catalog { get; }
        public ReviewQueue Queue { get; }
        public LibraryService Library { get; }
        public ReviewService Review { get; }

        public Task<DocumentReport> Read(string sourceId, string title, string text, string strictness = "strict") =>
            Library.ReadAsync(new DocumentRequest { SourceId = sourceId, Title = title, Text = text, Strictness = strictness });
    }

    [Fact]
    public async Task TwoArticlesNamingADustin_AreNotProofOfOnePerson()
    {
        var learning = new Learning();
        await learning.Read("wikijunior", "Ohio", "Dustin is a doctor. Dustin lives in Ohio.", "lenient");
        await learning.Read("simple-wikipedia", "Texas", "Dustin is a teacher. Dustin lives in Texas.", "lenient");
        var all = await learning.Graph.Identity.ListAsync("Dustin");
        Assert.Equal(new[] { "doctor, Ohio", "teacher, Texas" }, all.Select(e => e.Details).OrderBy(d => d, StringComparer.Ordinal));

        // Two things said of him agree: that one
        await learning.Read("simple-wikipedia", "Doctors", "Dustin is a doctor. Dustin lives in Ohio. Dustin likes music.", "lenient");
        Assert.Equal(2, (await learning.Graph.Identity.ListAsync("Dustin")).Count);
        Assert.Contains(await learning.Graph.Repository.GetEdgesForNodeAsync("dustin"), e => e.ToNodeId == "music");
    }

    [Fact]
    public async Task APlace_IsOnePlaceInEveryArticle()
    {
        var learning = new Learning();
        await learning.Read("wikijunior", "Penguins", "Penguins live in Antarctica. Antarctica is cold.", "lenient");
        await learning.Read("simple-wikipedia", "Seals", "Seals live in Antarctica. Antarctica is a continent.", "lenient");
        Assert.Single(await learning.Graph.Identity.ListAsync("Antarctica"));
    }

    private static ReadingGate.Verdict Gate(TestGraph g, string text, string strictness = "strict", string? topic = null)
    {
        var library = new LibraryService(g.Reading, g.Answerer, g.Scripts, new SourceCatalog(), new ReviewQueue(g.Clock), g.Clock);
        return library.Try(text, LibraryService.ParseStrictness(strictness), topic).Last().Verdict;
    }

    // ------------------------------------------------------------------ the reading gate

    [Fact]
    public void Gate_AcceptsAPlainClaim()
    {
        var verdict = Gate(new TestGraph(), "Penguins are birds.");
        Assert.True(verdict.Understood, verdict.Reason);
    }

    [Theory]
    [InlineData("Do penguins eat fish?", ReadingGate.Question)]
    [InlineData("Penguins are birds that live in the cold oceans of the south and eat fish and squid they catch while swimming.", ReadingGate.TooLong)]
    [InlineData("Penguins eat krill; seals eat penguins.", ReadingGate.ComplexPunctuation)]
    [InlineData("In most places, penguins eat fish.", ReadingGate.ComplexPunctuation)]
    [InlineData("Penguins eat fish because fish are easy to catch.", ReadingGate.ComplexClauses)]
    [InlineData("Penguins live in places where the land has no food.", ReadingGate.ComplexClauses)]
    [InlineData("This is why penguins are birds.", ReadingGate.UnclearReference)]
    [InlineData("30 is stored underground in aquifers.", ReadingGate.Misparsed)]
    [InlineData("Though these planets are far too hot for liquid water.", ReadingGate.Misparsed)]
    [InlineData("Ten more astronauts landed on the moon between 1969 and 1972.", ReadingGate.Misparsed)]
    [InlineData("Water is densest at 4 C.", ReadingGate.Misparsed)]
    [InlineData("Water exists as water vapor in the atmospheres of these planets.", ReadingGate.UnclearReference)]
    [InlineData("Finally, technology can help a lot.", ReadingGate.ComplexPunctuation)]
    public void Gate_TurnsAwayWhatItCannotReadReliably(string text, string reason)
    {
        var verdict = Gate(new TestGraph(), text);
        Assert.False(verdict.Understood);
        Assert.Equal(reason, verdict.Reason);
        Assert.NotNull(verdict.Explanation);
    }

    [Fact]
    public void Gate_StrictlyTakesPronounsOnlyWhenTheyMeanTheArticlesSubject()
    {
        var g = new TestGraph();
        const string text = "Penguins have flippers. They eat fish.";

        Assert.True(Gate(g, text, topic: "Penguin").Understood);
        var offTopic = Gate(g, text, topic: "Seal");
        Assert.Equal(ReadingGate.UnclearReference, offTopic.Reason);
        Assert.True(Gate(g, text, strictness: "normal", topic: "Seal").Understood);
        // An object pronoun is never its own clause's subject: the penguins eat the fish
        var eat = g.Compile("Penguins catch fish and eat them.").Sentences.Single().Result;
        Assert.Contains(eat.Pronouns, p => p.Word == "them" && p.Name == "fish");
        // A pronoun tied to what the same sentence named is safe whatever the topic
        Assert.True(Gate(g, "Dogs lick their owners.", topic: "Seal").Understood);
    }

    [Fact]
    public void Gate_LenientReadsAnythingWithAClaim()
    {
        var verdict = Gate(new TestGraph(), "Penguins eat fish because fish are easy to catch.", "lenient");
        Assert.True(verdict.Understood);
    }

    [Fact]
    public void Topic_IsTheLastPartOfTheTitle()
    {
        var topic = ReadingGate.TopicOf("Wikijunior:Solar System/Penguins");
        Assert.Contains("penguin", topic);
    }

    [Fact]
    public void DocumentText_KeepsOnlyTheProse()
    {
        var prepared = DocumentText.Prepare(
            "Penguins (Spheniscidae) are birds.[1]\n== Diet ==\nThey live in the U.S. zoos. About 70% of them swim.\n== References ==\nSmith, J. (2001).");

        Assert.Contains("Penguins are birds.", prepared);
        Assert.DoesNotContain("Spheniscidae", prepared);
        Assert.DoesNotContain("Diet", prepared);
        Assert.DoesNotContain("Smith", prepared);
        Assert.Contains("US zoos", prepared);
        Assert.Contains("70 percent", prepared);
    }

    // ------------------------------------------------------------------ reading fixes found on real articles

    [Fact]
    public void Reading_ButClausesDoNotInheritTheNegation()
    {
        var lines = new TestGraph().Compile("Penguins can't fly, but they can swim.").StoryStorage.ToList();
        Assert.Contains(lines, l => l.StartsWith("NOT(CAN", StringComparison.Ordinal) && l.Contains("fly"));
        Assert.DoesNotContain(lines, l => l.StartsWith("NOT(", StringComparison.Ordinal) && l.Contains("swim"));
    }

    [Fact]
    public void Reading_LayIsLayNotThePastOfLie()
    {
        var lines = new TestGraph().Compile("Penguins lay eggs.").StoryStorage.ToList();
        Assert.Contains("LAY: {penguin, egg}", lines);
    }

    [Fact]
    public void Reading_TheyMeansThePreviousSubjectNotItsObject()
    {
        var lines = new TestGraph().Compile("Penguins have flippers. They eat fish.").StoryStorage.ToList();
        Assert.Contains("EAT: {penguin, fish}", lines);
        Assert.DoesNotContain("EAT: {flipper, fish}", lines);
    }

    [Fact]
    public void RelationType_OppositeTogglesTheOuterNot()
    {
        Assert.Equal("NOT(CAN)", RelationType.Opposite("CAN"));
        Assert.Equal("CAN", RelationType.Opposite("NOT(CAN)"));
        Assert.Equal("NOT(CAN(MOVE))", RelationType.Opposite("CAN(MOVE)"));
    }

    // ------------------------------------------------------------------ the library

    [Fact]
    public async Task Library_LearnsWhatItUnderstandsAndSaysWhyItSkippedTheRest()
    {
        var l = new Learning();
        var report = await l.Read("simple-wikipedia", "Penguin",
            "Penguins are birds. They eat fish. Penguins eat fish because fish are easy to catch.");

        Assert.Equal(3, report.Summary.Sentences);
        Assert.Equal(2, report.Summary.Learned);
        Assert.Equal(1, report.Summary.NotUnderstood);
        Assert.Equal(ReadingGate.ComplexClauses, report.Sentences[2].Reason);
        Assert.Contains(l.Library.Gaps(), g => g.Reason == ReadingGate.ComplexClauses && g.Count == 1);

        var edge = await l.Graph.RequiredEdge("penguin", "EAT", "fish");
        var source = Assert.Single(edge.Sources);
        Assert.Equal("simple-wikipedia", source.SourceId);
        Assert.Equal(0.75, source.Reliability);
        Assert.Equal("Penguin", source.Provenance!.DocumentTitle);
        Assert.Equal(report.Id, source.Provenance.DocumentId);
    }

    [Fact]
    public async Task Library_ASourceIsOneWitnessHoweverOftenItRepeatsItself()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins eat fish.");
        var once = (await l.Graph.RequiredEdge("penguin", "EAT", "fish")).Confidence;

        // Wikijunior is on the same wiki family: it shares Simple Wikipedia's witness
        var again = await l.Read("wikijunior", "Penguins", "Penguins eat fish.");
        Assert.Equal(SentenceOutcomes.Known, again.Sentences[0].Outcome);
        var edge = await l.Graph.RequiredEdge("penguin", "EAT", "fish");
        Assert.Equal(once, edge.Confidence, 6);
        Assert.All(edge.Sources, s => Assert.Equal("simple-wikipedia", s.SourceId));

        // An independent publisher saying it is what raises confidence
        await l.Read("usgs", "Penguins", "Penguins eat fish.");
        Assert.True((await l.Graph.RequiredEdge("penguin", "EAT", "fish")).Confidence > once);
    }

    [Fact]
    public async Task Library_OnePlaceDeniedDoesNotDenySomePlace()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins cannot fly in the air.");
        var report = await l.Read("usgs", "Penguins", "Penguins live in places.");

        Assert.Equal(SentenceOutcomes.Learned, report.Sentences[0].Outcome);
        Assert.Empty(l.Queue.Open());
    }

    [Fact]
    public async Task Library_PutsAContradictionInTheReviewQueue()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins can fly.");
        var report = await l.Read("usgs", "Penguins", "Penguins cannot fly.");

        Assert.Equal(SentenceOutcomes.Disputed, report.Sentences[0].Outcome);
        var item = Assert.Single(l.Queue.Open());
        Assert.Equal("usgs", item.SourceId);
        Assert.Contains("fly", item.Sentence);
        Assert.NotEmpty(item.EdgeIds);

        // The Review tab gets both sides from the graph: what the sentence added and what memory held
        var view = Assert.Single(await l.Review.QueueAsync());
        Assert.Contains(view.Added, f => f.From == "penguin" && f.Type == "NOT(CAN(MOVE))" && f.To == "fly");
        Assert.Contains(view.Held, f => f.From == "penguin" && f.Type == "CAN(MOVE)" && f.To == "fly");
    }

    // ------------------------------------------------------------------ review

    [Fact]
    public async Task Review_ConfirmAddsTheReviewerAsAWitness()
    {
        var l = new Learning();
        await l.Read("genericskb", "Penguins", "Penguins eat fish.");
        var edge = await l.Graph.RequiredEdge("penguin", "EAT", "fish");

        var result = await l.Review.ConfirmAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });

        var confirmed = await l.Graph.RequiredEdge("penguin", "EAT", "fish");
        Assert.True(confirmed.Confidence > edge.Confidence);
        Assert.Contains(confirmed.Sources, s => s.SourceId == "reviewer:ana" && s.Reliability == 0.95);
        Assert.Equal(ReviewService.Confirmed, confirmed.Metadata[ReviewService.ReviewKey]);
        Assert.Equal("confirmed", result.Fact!.Review);
    }

    [Fact]
    public async Task Review_OverruleFlipsTheAnswerButKeepsTheRecord()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins can fly.");
        Assert.Equal(Verdicts.Yes, (await l.Graph.Ask("Can penguins fly?")).Verdict);
        var edge = await l.Graph.RequiredEdge("penguin", "CAN(MOVE)", "story:fly");

        var result = await l.Review.OverruleAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana", Note = "Penguins swim, they do not fly." });

        Assert.Equal(Verdicts.No, (await l.Graph.Ask("Can penguins fly?")).Verdict);
        var kept = await l.Graph.RequiredEdge("penguin", "CAN(MOVE)", "story:fly");
        Assert.Equal(ReviewService.Overruled, kept.Metadata[ReviewService.ReviewKey]);
        Assert.Equal("NOT(CAN(MOVE))", result.Opposite!.Type);
    }

    [Fact]
    public async Task Review_UndoingAnOverruleRestoresTheAnswer()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins can fly.");
        var edge = await l.Graph.RequiredEdge("penguin", "CAN(MOVE)", "story:fly");
        var overrule = await l.Review.OverruleAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });
        Assert.Equal(Verdicts.No, (await l.Graph.Ask("Can penguins fly?")).Verdict);
        Assert.Equal("fly", overrule.Opposite!.To);

        // Undoing the reviewer's opposite undoes the overrule
        await l.Review.RetractAsync(new ReviewRequest { EdgeId = overrule.Opposite.EdgeId, Reviewer = "Ana" });

        Assert.Equal(Verdicts.Yes, (await l.Graph.Ask("Can penguins fly?")).Verdict);
        Assert.Null(await l.Graph.Edge("penguin", "NOT(CAN(MOVE))", "story:fly"));
        Assert.False((await l.Graph.RequiredEdge("penguin", "CAN(MOVE)", "story:fly")).Metadata.ContainsKey(ReviewService.ReviewKey));
        Assert.DoesNotContain(l.Graph.Repository.AllEdges(), e => e.Sources.Any(s => s.SourceId == "reviewer:ana"));
    }

    [Fact]
    public async Task Review_UndoingAConfirmTakesTheReviewerOut()
    {
        var l = new Learning();
        await l.Read("genericskb", "Penguins", "Penguins eat fish.");
        var before = (await l.Graph.RequiredEdge("penguin", "EAT", "fish")).Confidence;
        var edge = await l.Graph.RequiredEdge("penguin", "EAT", "fish");
        await l.Review.ConfirmAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });

        var result = await l.Review.RetractAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });

        Assert.Equal(before, result.Fact!.Confidence, 6);
        Assert.Null(result.Fact.Review);
        Assert.DoesNotContain(l.Graph.Repository.AllEdges(), e => e.Sources.Any(s => s.SourceId == "reviewer:ana"));
    }

    [Fact]
    public async Task Review_OverruleReachesOnlyWhatTheStorySaysOfThatFact()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins eat fish and squid.");
        var edge = await l.Graph.RequiredEdge("penguin", "EAT", "fish");

        await l.Review.OverruleAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });

        Assert.Equal(Verdicts.No, (await l.Graph.Ask("Do penguins eat fish?")).Verdict);
        Assert.Equal(Verdicts.Yes, (await l.Graph.Ask("Do penguins eat squid?")).Verdict);
    }

    [Fact]
    public async Task Review_AMisreadEventIsForgotten()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins can fly.");
        var edge = await l.Graph.RequiredEdge("penguin", "CAN(MOVE)", "story:fly");

        await l.Review.MisreadAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });

        Assert.Equal(Verdicts.Unknown, (await l.Graph.Ask("Can penguins fly?")).Verdict);
    }

    [Fact]
    public async Task Review_MisreadWithdrawsTheReadersClaimAndKeepsTheSentence()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins eat fish.");
        var edge = await l.Graph.RequiredEdge("penguin", "EAT", "fish");

        await l.Review.MisreadAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });

        Assert.Null(await l.Graph.Edge("penguin", "EAT", "fish"));
        var misread = Assert.Single(l.Review.Misreads());
        Assert.Contains("Penguins eat fish.", misread.Sentences);
        Assert.Contains("Penguin", misread.Documents);
    }

    [Fact]
    public async Task Review_MisreadKeepsWhatAReviewerVouchedFor()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins eat fish.");
        var edge = await l.Graph.RequiredEdge("penguin", "EAT", "fish");
        await l.Review.ConfirmAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });

        await l.Review.MisreadAsync(new ReviewRequest { EdgeId = edge.Id, Reviewer = "Ana" });

        var kept = await l.Graph.RequiredEdge("penguin", "EAT", "fish");
        Assert.All(kept.Sources, s => Assert.Equal("reviewer:ana", s.SourceId));
    }

    [Fact]
    public async Task Review_ReweighingASourceChangesEveryFactItGave()
    {
        var l = new Learning();
        await l.Read("simple-wikipedia", "Penguin", "Penguins eat fish. Penguins are birds.");
        var before = (await l.Graph.RequiredEdge("penguin", "EAT", "fish")).Confidence;

        var touched = await l.Review.SetSourceReliabilityAsync("wikijunior", 0.3);

        Assert.True(touched >= 2);
        Assert.Equal(0.3, l.Catalog.Find("wikijunior")!.Reliability);
        Assert.Equal(0.3, l.Catalog.Find("simple-wikipedia")!.Reliability);
        Assert.True((await l.Graph.RequiredEdge("penguin", "EAT", "fish")).Confidence < before);
    }

    [Fact]
    public async Task Review_TeachingIsWrittenAtTheReviewersReliability()
    {
        var l = new Learning();
        var turn = await l.Review.TeachAsync("Penguins can swim.", "Ana");

        Assert.Equal("reviewer:ana", turn.SourceId);
        var edge = await l.Graph.RequiredEdge("penguin", "CAN(MOVE)", "story:swim");
        Assert.Contains(edge.Sources, s => s.SourceId == "reviewer:ana" && s.Reliability == 0.95);
    }

    // ------------------------------------------------------------------ molecules

    private static PrimeMolecule Lick(params ScriptExample[] examples) => new()
    {
        Name = "lick test",
        Verbs = ["lick"],
        Components = [new MoleculeComponent { Relation = "TOUCH", From = "subject", To = "object" }, new MoleculeComponent { Relation = "INSTRUMENT", From = "story", To = "#tongue" }],
        Examples = examples.ToList()
    };

    private static MoleculeWorkbench Workbench(TestGraph g, string? directory) =>
        new(g.Scripts, g.Reading, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["PrimeForge:DataDirectory"] = directory ?? "" }).Build(),
            NullLogger<MoleculeWorkbench>.Instance);

    [Fact]
    public void Molecule_WithoutExamplesOrWithBadReferencesIsRefused()
    {
        var g = new TestGraph(scripts: new PrimeScriptRepository());
        var bench = Workbench(g, null);

        var noExamples = bench.Test(Lick(), save: false);
        Assert.False(noExamples.Valid);
        Assert.NotEmpty(noExamples.Problems);

        var bad = Lick(new ScriptExample { Sentence = "Dogs lick hands.", Expect = ["TOUCH: {dog, hand}"] });
        bad.Components[0].To = "elsewhere";
        Assert.Contains(bench.Test(bad, save: false).Problems, p => p.Contains("elsewhere"));
    }

    [Fact]
    public void Molecule_IsTriedInPlaceAndOnlyKeptWhenSavedAndPassing()
    {
        var g = new TestGraph(scripts: new PrimeScriptRepository());
        var bench = Workbench(g, null);
        var molecule = Lick(new ScriptExample { Sentence = "Dogs lick hands.", Expect = ["TOUCH: {dog, hand}", "INSTRUMENT: {story:lick, tongue}"] });

        var tried = bench.Test(molecule, save: false);
        Assert.True(tried.Valid, string.Join("; ", tried.Examples.SelectMany(e => e.Missing)));
        Assert.False(tried.Saved);
        Assert.DoesNotContain(g.Scripts.GetAllMolecules(), m => m.Name == "LICK_TEST");

        var failing = Lick(new ScriptExample { Sentence = "Dogs lick hands.", Expect = ["TOUCH: {dog, foot}"] });
        var failed = bench.Test(failing, save: true);
        Assert.False(failed.Valid);
        Assert.False(failed.Saved);
        Assert.Contains("TOUCH: {dog, foot}", failed.Examples[0].Missing);
    }

    [Fact]
    public void Molecule_SavedIsLoadedAgainAndCanBeDeleted()
    {
        var directory = Path.Combine(Path.GetTempPath(), "primeforge-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var g = new TestGraph(scripts: new PrimeScriptRepository());
            var saved = Workbench(g, directory).Test(Lick(new ScriptExample { Sentence = "Dogs lick hands.", Expect = ["TOUCH: {dog, hand}"] }), save: true);
            Assert.True(saved.Saved);
            Assert.True(File.Exists(Path.Combine(directory, "molecules.json")));

            var later = new TestGraph(scripts: new PrimeScriptRepository());
            var bench = Workbench(later, directory);
            Assert.Contains(bench.Custom(), m => m.Name == "LICK_TEST");
            Assert.Contains("INSTRUMENT: {story:lick, tongue}", later.Compile("Dogs lick hands.").StoryStorage);
            Assert.False(later.Scripts.IsBuiltIn("LICK_TEST"));

            Assert.True(bench.Delete("LICK_TEST"));
            Assert.Empty(Workbench(new TestGraph(scripts: new PrimeScriptRepository()), directory).Custom());
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}

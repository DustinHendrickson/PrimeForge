using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>
/// Runs every example sentence declared in PrimeScripts.json through the full pipeline. Adding a prime or a script
/// means adding examples to the JSON; this test picks them up automatically.
/// </summary>
[Trait("Category", "Unit")]
public class PrimeScriptExampleTests
{
    private static readonly PrimeScriptRepository Library = new();

    public static IEnumerable<object[]> ScriptExamples() =>
        Library.GetAllScripts().SelectMany(s => s.Examples.Select((e, i) => new object[] { s.ScriptId, i }));

    public static IEnumerable<object[]> MoleculeExamples() =>
        Library.GetAllMolecules().SelectMany(m => m.Examples.Select((e, i) => new object[] { m.Name, i }));

    [Theory]
    [MemberData(nameof(ScriptExamples))]
    public void ScriptExample_ProducesExpectedStoryStorage(string scriptId, int exampleIndex)
    {
        var script = Library.GetAllScripts().Single(s => s.ScriptId == scriptId);
        var example = script.Examples[exampleIndex];
        var read = new TestGraph().Compile(example.Sentence);

        StoryStorageAssert.Check(read, example.Expect, example.Reject, $"[{scriptId}] \"{example.Sentence}\"");
        // Traceability: the script appears in provenance, either as the writer or as an operator that wrapped a fact
        Assert.Contains(read.Sentences.SelectMany(s => s.Result.Triples), t => t.Provenance.ScriptId == scriptId
            || t.Metadata.TryGetValue("operatorScripts", out var ops) && ops.Split(',').Contains(scriptId)
            || t.Metadata.TryGetValue("alsoScripts", out var also) && also.Split(',').Contains(scriptId));
    }

    [Theory]
    [MemberData(nameof(MoleculeExamples))]
    public void MoleculeExample_ProducesExpectedStoryStorage(string molecule, int exampleIndex)
    {
        var example = Library.GetAllMolecules().Single(m => m.Name == molecule).Examples[exampleIndex];
        var read = new TestGraph().Compile(example.Sentence);

        StoryStorageAssert.Check(read, example.Expect, example.Reject, $"[molecule {molecule}] \"{example.Sentence}\"");
    }
}

[Trait("Category", "Unit")]
public class PrimeCoverageTests
{
    private static readonly PrimeScriptRepository Library = new();

    [Fact]
    public void Inventory_HasAllSixtyFiveNsmPrimes()
    {
        Assert.Equal(65, NsmPrimes.All.Count);
        Assert.Equal(65, NsmPrimes.Ids.Count);
    }

    [Fact]
    public void EveryPrime_IsImplementedByAScriptWithAnExample()
    {
        var covered = Library.GetAllScripts().Where(s => s.Examples.Count > 0).Select(s => s.PrimeType).ToHashSet();
        var missing = NsmPrimes.All.Where(p => !covered.Contains(p.Id)).Select(p => p.Id).ToList();

        Assert.True(missing.Count == 0, "Primes without a Prime Script: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryScript_HasAtLeastOneExample()
    {
        var withoutExamples = Library.GetAllScripts().Where(s => s.Examples.Count == 0).Select(s => s.ScriptId).ToList();

        Assert.True(withoutExamples.Count == 0, "Scripts without examples: " + string.Join(", ", withoutExamples));
    }

    [Fact]
    public void Library_RejectsUnknownPrimesAndOverrides()
    {
        var badPrime = new PrimeScriptLibrary { Scripts = { new PrimeScript { ScriptId = "x", PrimeType = "BANANA" } } };
        var badOverride = new PrimeScriptLibrary { Scripts = { new PrimeScript { ScriptId = "x", Overrides = { "missing" } } } };

        Assert.Throws<InvalidDataException>(() => new PrimeScriptRepository(badPrime));
        Assert.Throws<InvalidDataException>(() => new PrimeScriptRepository(badOverride));
    }
}

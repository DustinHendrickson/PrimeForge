using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrimeForge;

public class MoleculeExampleResult
{
    public string Sentence { get; set; } = string.Empty;
    public bool Passed { get; set; }
    public List<string> Missing { get; set; } = new();
    public List<string> Unwanted { get; set; } = new();

    /// <summary>Everything the sentence produced, for comparing against what was expected.</summary>
    public List<string> Produced { get; set; } = new();
}

public class MoleculeTestResult
{
    public bool Valid { get; set; }
    public List<string> Problems { get; set; } = new();
    public List<MoleculeExampleResult> Examples { get; set; } = new();
    public bool Saved { get; set; }

    /// <summary>Verbs another molecule already gives a meaning; both will apply.</summary>
    public List<string> SharedVerbs { get; set; } = new();
}

/// <summary>
/// Lets a person teach PrimeForge what a verb means, in primes: a molecule (WALK = MOVE + legs + ground contact) is a
/// list of verbs and the relations every use of them implies. A molecule is only kept when its own examples read the
/// way its author says they should, so a definition cannot silently break reading. Saved molecules live in
/// {DataDirectory}/molecules.json and are loaded at start-up.
/// </summary>
public class MoleculeWorkbench
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    /// <summary>What a component's from and to may name.</summary>
    public static readonly IReadOnlyList<string> References = new[]
    {
        "subject", "lone_subject (the subject when there is no object)", "object", "indirect_object", "complement", "story", "#concept (any word, e.g. #leg)", "pobj:with (the object of a preposition)", "place:to (the same, only if one can be in it)"
    };

    private readonly IPrimeScriptRepository _scripts;
    private readonly IReadingService _reading;
    private readonly ILogger<MoleculeWorkbench> _log;
    private readonly string? _file;
    private readonly object _lock = new();

    public MoleculeWorkbench(IPrimeScriptRepository scripts, IReadingService reading, IConfiguration configuration, ILogger<MoleculeWorkbench> log)
    {
        _scripts = scripts;
        _reading = reading;
        _log = log;
        _file = DataFolder.Resolve(configuration) is { } folder ? Path.Combine(folder, "molecules.json") : null;
        Load();
    }

    /// <summary>Where saved molecules are kept (null when saving is off).</summary>
    public string? FilePath => _file;

    public IReadOnlyList<PrimeMolecule> Custom() => _scripts.GetAllMolecules().Where(m => !_scripts.IsBuiltIn(m.Name)).ToList();

    /// <summary>Checks a molecule and runs its examples with it in place; keeps it only when asked and everything passes.</summary>
    public MoleculeTestResult Test(PrimeMolecule molecule, bool save)
    {
        var result = new MoleculeTestResult();
        Normalize(molecule);
        result.Problems.AddRange(Problems(molecule));
        result.SharedVerbs = _scripts.GetAllMolecules()
            .Where(m => !string.Equals(m.Name, molecule.Name, StringComparison.OrdinalIgnoreCase))
            .SelectMany(m => m.Verbs).Intersect(molecule.Verbs, StringComparer.OrdinalIgnoreCase).Distinct().ToList();
        if (result.Problems.Count > 0) return result;

        lock (_lock)
        {
            var previous = _scripts.GetAllMolecules().FirstOrDefault(m => string.Equals(m.Name, molecule.Name, StringComparison.OrdinalIgnoreCase));
            _scripts.AddMolecule(molecule);
            var keep = false;
            try
            {
                result.Examples = molecule.Examples.Select(Run).ToList();
                result.Valid = result.Examples.All(e => e.Passed);
                keep = save && result.Valid;
                if (keep)
                {
                    Persist();
                    result.Saved = true;
                }
            }
            finally
            {
                if (!keep)
                {
                    _scripts.RemoveMolecule(molecule.Name);
                    if (previous != null) _scripts.AddMolecule(previous);
                }
            }
        }
        return result;
    }

    public bool Delete(string name)
    {
        lock (_lock)
        {
            if (!_scripts.RemoveMolecule(name)) return false;
            Persist();
            return true;
        }
    }

    private MoleculeExampleResult Run(ScriptExample example)
    {
        var produced = _reading.Compile(example.Sentence, new DiscourseContext("molecule-test", "author")).StoryStorage.ToList();
        var missing = example.Expect.Where(e => !produced.Contains(e)).ToList();
        var unwanted = example.Reject.Where(produced.Contains).ToList();
        return new MoleculeExampleResult
        {
            Sentence = example.Sentence, Missing = missing, Unwanted = unwanted, Produced = produced,
            Passed = missing.Count == 0 && unwanted.Count == 0
        };
    }

    private static void Normalize(PrimeMolecule molecule)
    {
        molecule.Name = Regex.Replace(molecule.Name.Trim().ToUpperInvariant(), "[^A-Z0-9_]+", "_").Trim('_');
        molecule.Verbs = molecule.Verbs.Select(v => v.Trim().ToLowerInvariant()).Where(v => v.Length > 0).Distinct().ToList();
        foreach (var c in molecule.Components)
        {
            c.Relation = c.Relation.Trim();
            c.From = c.From.Trim();
            c.To = c.To.Trim();
            c.Time = string.IsNullOrWhiteSpace(c.Time) ? null : c.Time.Trim().ToLowerInvariant();
        }
        molecule.Examples = molecule.Examples.Where(e => e.Sentence.Trim().Length > 0).ToList();
    }

    private IEnumerable<string> Problems(PrimeMolecule molecule)
    {
        if (molecule.Name.Length == 0) yield return "Give the molecule a name (e.g. SWIM).";
        else if (_scripts.IsBuiltIn(molecule.Name)) yield return $"{molecule.Name} is a built-in molecule: choose another name.";
        if (molecule.Verbs.Count == 0) yield return "List at least one verb it defines.";
        foreach (var verb in molecule.Verbs.Where(v => !Regex.IsMatch(v, "^[a-z][a-z-]*$"))) yield return $"\"{verb}\" is not a single verb.";
        if (molecule.Components.Count == 0) yield return "Add at least one component (relation, from, to).";
        foreach (var c in molecule.Components)
        {
            if (!Regex.IsMatch(c.Relation, @"^[A-Za-z_]+(\([A-Za-z_(), ]+\))?$") || c.Relation.Count(ch => ch == '(') != c.Relation.Count(ch => ch == ')')) yield return $"\"{c.Relation}\" is not a relation name (e.g. MOVE, TOUCH, AFTER(DESCRIPTOR)).";
            if (c.Time is not (null or FactTime.Until or FactTime.Since)) yield return $"\"{c.Time}\" is not a time: use until (it held up to the event) or since (it holds from then on).";
            if (c.Time != null && !FactTimeline.IsState(RelationType.Parse(c.Relation).Core)) yield return $"\"{c.Relation}\" is not a state, so it cannot hold until or since an event.";
            foreach (var reference in new[] { c.From, c.To }.Where(r => !IsReference(r))) yield return $"\"{reference}\" is not something a component can name: use {string.Join(", ", References)}.";
        }
        if (molecule.Examples.Count == 0) yield return "Add an example sentence with the facts it should produce: that is how the molecule is checked.";
        foreach (var e in molecule.Examples.Where(e => e.Expect.Count == 0)) yield return $"Say what \"{e.Sentence}\" should produce.";
    }

    private static bool IsReference(string reference) =>
        reference is "subject" or "lone_subject" or "place:object" or "object" or "indirect_object" or "complement" or "story"
        || Regex.IsMatch(reference, @"^#[a-z][a-z -]*$")
        || Regex.IsMatch(reference, @"^(pobj|place):[a-z]+(,[a-z]+)*$");

    private void Load()
    {
        if (_file == null || !File.Exists(_file)) return;
        try
        {
            foreach (var molecule in JsonSerializer.Deserialize<List<PrimeMolecule>>(File.ReadAllText(_file), Json) ?? new())
            {
                if (_scripts.IsBuiltIn(molecule.Name)) continue;
                _scripts.AddMolecule(molecule);
            }
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            _log.LogWarning(e, "Could not load saved molecules from {File}", _file);
        }
    }

    private void Persist()
    {
        if (_file == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, JsonSerializer.Serialize(Custom(), Json));
    }
}

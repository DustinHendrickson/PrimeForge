using System.Reflection;
using System.Text.Json;

namespace PrimeForge;

/// <summary>
/// Loads Prime Scripts and prime molecules from prime-scripts.json (embedded in the assembly, or a file path
/// supplied for iteration). Script order in the file is evaluation order within a phase.
/// </summary>
public class PrimeScriptRepository : IPrimeScriptRepository
{
    public const string ResourceName = "PrimeForge.PrimeScripts.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly PrimeScriptLibrary _library;

    public PrimeScriptRepository() : this(LoadEmbedded()) { }

    public PrimeScriptRepository(PrimeScriptLibrary library)
    {
        Validate(library);
        _library = library;
    }

    public static PrimeScriptRepository FromFile(string path) => new(Parse(File.ReadAllText(path)));

    public static PrimeScriptLibrary Parse(string json) =>
        JsonSerializer.Deserialize<PrimeScriptLibrary>(json, JsonOptions) ?? throw new InvalidDataException("Empty Prime Script library.");

    public PrimeScript? GetScriptByType(string primeType) => _library.Scripts.FirstOrDefault(s => s.PrimeType == primeType);

    public List<PrimeScript> GetAllScripts() => _library.Scripts;

    public List<PrimeMolecule> GetAllMolecules() => _library.Molecules;

    private static PrimeScriptLibrary LoadEmbedded()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} not found.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    private static void Validate(PrimeScriptLibrary library)
    {
        var duplicate = library.Scripts.GroupBy(s => s.ScriptId).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null) throw new InvalidDataException($"Duplicate Prime Script id '{duplicate.Key}'.");

        foreach (var script in library.Scripts)
        {
            if (script.PrimeType.Length > 0 && !NsmPrimes.Ids.Contains(script.PrimeType))
                throw new InvalidDataException($"Script '{script.ScriptId}' names unknown prime '{script.PrimeType}'.");
            var unknown = script.Overrides.FirstOrDefault(o => library.Scripts.All(s => s.ScriptId != o));
            if (unknown != null) throw new InvalidDataException($"Script '{script.ScriptId}' overrides unknown script '{unknown}'.");
        }
    }
}

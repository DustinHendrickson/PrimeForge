namespace PrimeForge;

public interface IPrimeScriptRepository
{
    PrimeScript? GetScriptByType(string primeType);
    List<PrimeScript> GetAllScripts();
    List<PrimeMolecule> GetAllMolecules();

    /// <summary>Adds a molecule (a person's definition of a verb in primes). Replaces one with the same name.</summary>
    void AddMolecule(PrimeMolecule molecule);

    /// <summary>Removes an added molecule; built-in ones stay. False when there was none.</summary>
    bool RemoveMolecule(string name);

    /// <summary>True for molecules shipped in PrimeScripts.json.</summary>
    bool IsBuiltIn(string moleculeName);
}

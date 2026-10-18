namespace PrimeForge;

public interface IPrimeScriptRepository
{
    PrimeScript? GetScriptByType(string primeType);
    List<PrimeScript> GetAllScripts();
    List<PrimeMolecule> GetAllMolecules();
}

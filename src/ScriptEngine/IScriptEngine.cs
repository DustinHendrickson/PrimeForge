namespace PrimeForge;

public interface IScriptEngine
{
    void Evaluate(RgTreeDto rgTree, List<PrimeScript> scripts, SemanticResult result);

    /// <summary>Evaluates one sentence within a discourse so referents and pronouns resolve across sentences.</summary>
    void Evaluate(RgTreeDto rgTree, List<PrimeScript> scripts, SemanticResult result, DiscourseContext discourse);
}

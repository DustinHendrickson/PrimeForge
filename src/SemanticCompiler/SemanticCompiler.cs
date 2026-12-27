namespace PrimeForge;

public class SemanticCompiler : ISemanticCompiler
{
    private readonly IScriptEngine _scriptEngine;
    private readonly IPrimeScriptRepository _scriptRepo;

    public SemanticCompiler(IScriptEngine scriptEngine, IPrimeScriptRepository scriptRepo)
    {
        _scriptEngine = scriptEngine;
        _scriptRepo = scriptRepo;
    }

    public SemanticResult Compile(RgTreeDto rgTree) =>
        Compile(rgTree, new DiscourseContext(rgTree.SentenceId.Length > 0 ? rgTree.SentenceId : "d"));

    public SemanticResult Compile(RgTreeDto rgTree, DiscourseContext discourse)
    {
        var result = new SemanticResult();
        Attachments.Apply(rgTree, _scriptRepo.GetAllMolecules(), discourse.Pass);
        _scriptEngine.Evaluate(rgTree, _scriptRepo.GetAllScripts(), result, discourse);
        return result;
    }
}

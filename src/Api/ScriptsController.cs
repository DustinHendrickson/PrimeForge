using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

/// <summary>The Prime Script workbench: see what each script reads, try sentences, and define verbs as molecules.</summary>
[ApiController]
[Route("api/scripts")]
public class ScriptsController : ControllerBase
{
    private readonly IPrimeScriptRepository _scripts;
    private readonly LibraryService _library;
    private readonly MoleculeWorkbench _workbench;

    public ScriptsController(IPrimeScriptRepository scripts, LibraryService library, MoleculeWorkbench workbench)
    {
        _scripts = scripts;
        _library = library;
        _workbench = workbench;
    }

    /// <summary>Every Prime Script and molecule, with the example sentences that document it.</summary>
    [HttpGet]
    public IActionResult List() => Ok(new
    {
        scripts = _scripts.GetAllScripts().Select(s => new
        {
            s.ScriptId, s.PrimeType, s.Category, s.Description, s.Phase,
            examples = s.Examples.Select(e => new { e.Sentence, e.Expect })
        }),
        molecules = _scripts.GetAllMolecules().Select(m => new
        {
            m.Name, m.Description, m.Verbs, m.Components, m.Examples, custom = !_scripts.IsBuiltIn(m.Name)
        }),
        references = MoleculeWorkbench.References,
        moleculeFile = _workbench.FilePath
    });

    /// <summary>
    /// Reads sentences without writing anything: each fact with the script that produced it, and whether the library
    /// would learn from the sentence (and if not, why).
    /// </summary>
    [HttpPost("try")]
    public IActionResult Try([FromBody] TryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Sentence)) return BadRequest("sentence is required.");
        try
        {
            var strictness = LibraryService.ParseStrictness(request.Strictness);
            return Ok(_library.Try(request.Sentence, strictness, request.Topic).Select(r => new
            {
                r.Sentence.Text,
                r.Sentence.SyntaxTree,
                r.Sentence.RgTree.Mood,
                understood = r.Verdict.Understood,
                reason = r.Verdict.Reason,
                detail = r.Verdict.Detail,
                explanation = r.Verdict.Explanation,
                verbs = Verbs(r.Sentence.RgTree).Distinct(),
                pronouns = r.Sentence.Result.Pronouns.Select(p => $"{p.Word} → {p.Name}"),
                facts = r.Sentence.Result.Triples
                    // "IS: {flipper, flipper}" ties a mention to its referent: bookkeeping, not a fact
                    .Where(t => !t.IsStoryEdge && !string.Equals(t.Subject, t.Object, StringComparison.OrdinalIgnoreCase))
                    .Select(t => new
                    {
                        line = t.ToString(),
                        script = t.Metadata.GetValueOrDefault("script") ?? t.Provenance.ScriptId,
                        also = t.Metadata.GetValueOrDefault("alsoScripts"),
                        lexical = t.Metadata.GetValueOrDefault("lexical") == "true"
                    })
            }));
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }

    /// <summary>Checks a molecule against its own examples; with save=true, keeps it when they all pass.</summary>
    [HttpPost("molecules")]
    public IActionResult TestMolecule([FromBody] MoleculeRequest request)
    {
        try
        {
            return Ok(_workbench.Test(request.Molecule, request.Save));
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }

    [HttpDelete("molecules/{name}")]
    public IActionResult DeleteMolecule(string name) =>
        _workbench.Delete(name) ? NoContent() : NotFound($"No added molecule '{name}' (built-in molecules cannot be removed here).");

    private static IEnumerable<string> Verbs(RgTreeDto tree) => tree.Verbs.Select(v => v.Lemma).Concat(tree.Clauses.SelectMany(c => Verbs(c.Tree)));
}

public class TryRequest
{
    public string Sentence { get; set; } = string.Empty;
    public string Strictness { get; set; } = "strict";

    /// <summary>What the text is about (an article title): strictly, "it" and "they" must mean this.</summary>
    public string? Topic { get; set; }
}

public class MoleculeRequest
{
    public PrimeMolecule Molecule { get; set; } = new();
    public bool Save { get; set; }
}

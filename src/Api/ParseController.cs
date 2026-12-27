using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

[ApiController]
[Route("api/[controller]")]
public class ParseController : ControllerBase
{
    private readonly IReadingService _reading;
    private readonly IGroundingPayloadBuilder _payloadBuilder;
    private readonly InterpretationService _interpretations;

    public ParseController(IReadingService reading, IGroundingPayloadBuilder payloadBuilder, InterpretationService interpretations)
    {
        _interpretations = interpretations;
        _reading = reading;
        _payloadBuilder = payloadBuilder;
    }

    /// <summary>Reads text and writes its meaning to the graph (upsert + reinforce).</summary>
    [HttpPost]
    public async Task<IActionResult> ParseSentence([FromBody] ParseRequest request)
    {
        var read = await _reading.ReadAsync(new ReadRequest
        {
            Text = request.Sentence,
            SourceId = request.SourceId,
            Role = request.Role,
            Reliability = request.Reliability,
            ConversationId = request.ConversationId,
            SpeakerId = request.SpeakerId,
            AddresseeId = request.AddresseeId
        });

        return Ok(new ParseResponse
        {
            DiscourseId = read.DiscourseId,
            Sentences = read.Sentences.Select(s => new ParsedSentence
            {
                SentenceId = s.SentenceId,
                Text = s.Text,
                SyntaxTree = s.SyntaxTree,
                StoryStorage = s.StoryStorage,
                Choices = s.Interpretation?.Choices ?? s.Choices,
                InterpretationId = s.Interpretation?.Id,
                Unread = s.Unread,
                Payload = _payloadBuilder.Build(s.Settled, s.Settled.Triples.Select(t => t.Provenance).ToList())
            }).ToList()
        });
    }

    /// <summary>Compiles text without writing anything: shows the syntax tree, RG Tree and Prime Story Storage.</summary>
    [HttpPost("preview")]
    public IActionResult Preview([FromBody] ParseRequest request)
    {
        var read = _reading.Compile(request.Sentence, new DiscourseContext("preview", request.SpeakerId ?? request.SourceId));
        return Ok(read.Sentences.Select(s => new { s.SentenceId, s.Text, s.SyntaxTree, s.RgTree, s.StoryStorage, s.Unread, Choices = s.Interpretation?.Choices ?? s.Choices,
            Readings = s.Interpretation?.Variants.Select(v => new { If = s.Interpretation.Describe(v), Facts = v.Facts.Select(f => f.ToString()) }) }));
    }

    /// <summary>Sentences whose reading nobody has settled (all=true: settled ones too), with their choices and what each reading would add.</summary>
    [HttpGet("interpretations")]
    public IActionResult Interpretations([FromQuery] bool all = false) => Ok(_interpretations.List(!all));

    /// <summary>Says which reading was meant (optionId null takes it back). What follows from it is stored; what an earlier choice stored is withdrawn.</summary>
    [HttpPost("resolve")]
    public async Task<IActionResult> Resolve([FromBody] ResolveRequest request)
    {
        try
        {
            return Ok(await _interpretations.ResolveAsync(request.InterpretationId, request.ChoiceId, request.OptionId, request.By));
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }
}

public class ParseRequest
{
    public string Sentence { get; set; } = string.Empty;

    /// <summary>Identifies an independent source (document, speaker, feed). Repeats from one source never raise confidence.</summary>
    public string SourceId { get; set; } = "api";

    /// <summary>user, llm, document or system: sets the default reliability.</summary>
    public string Role { get; set; } = "user";

    /// <summary>0..1; null uses the role's default reliability.</summary>
    public double? Reliability { get; set; }

    /// <summary>Messages with the same conversation id share referents and pronouns.</summary>
    public string? ConversationId { get; set; }

    public string? SpeakerId { get; set; }
    public string? AddresseeId { get; set; }
}

public class ResolveRequest
{
    public string InterpretationId { get; set; } = string.Empty;
    public string ChoiceId { get; set; } = string.Empty;
    public string? OptionId { get; set; }

    /// <summary>Who says so; recorded on every fact it stores.</summary>
    public string By { get; set; } = "user";
}

public class ParseResponse
{
    public string DiscourseId { get; set; } = string.Empty;
    public List<ParsedSentence> Sentences { get; set; } = new();
}

public class ParsedSentence
{
    public string SentenceId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string SyntaxTree { get; set; } = string.Empty;
    public List<string> StoryStorage { get; set; } = new();

    /// <summary>Where it could be read more than one way, with every option and what settled it (status open: nothing did).</summary>
    public List<Choice> Choices { get; set; } = new();

    /// <summary>Set while the reading is open: answer with POST /api/parse/resolve.</summary>
    public string? InterpretationId { get; set; }

    /// <summary>Words the grammar found no place for.</summary>
    public List<string> Unread { get; set; } = new();
    public GroundingPayload Payload { get; set; } = new();
}

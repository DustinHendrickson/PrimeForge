using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

[ApiController]
[Route("api/[controller]")]
public class ParseController : ControllerBase
{
    private readonly IReadingService _reading;
    private readonly IGroundingPayloadBuilder _payloadBuilder;

    public ParseController(IReadingService reading, IGroundingPayloadBuilder payloadBuilder)
    {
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
                Payload = _payloadBuilder.Build(s.Result, s.Result.Triples.Select(t => t.Provenance).ToList())
            }).ToList()
        });
    }

    /// <summary>Compiles text without writing anything: shows the syntax tree, RG Tree and Prime Story Storage.</summary>
    [HttpPost("preview")]
    public IActionResult Preview([FromBody] ParseRequest request)
    {
        var read = _reading.Compile(request.Sentence, new DiscourseContext("preview", request.SpeakerId ?? request.SourceId));
        return Ok(read.Sentences.Select(s => new { s.SentenceId, s.Text, s.SyntaxTree, s.RgTree, s.StoryStorage }));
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
    public GroundingPayload Payload { get; set; } = new();
}

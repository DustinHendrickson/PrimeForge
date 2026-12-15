using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

[ApiController]
[Route("api/query")]
public class QueryController : ControllerBase
{
    private readonly IQueryService _queryService;
    private readonly IQuestionAnswerer _answerer;

    public QueryController(IQueryService queryService, IQuestionAnswerer answerer)
    {
        _queryService = queryService;
        _answerer = answerer;
    }

    /// <summary>
    /// Answers questions in natural language from what has been read: yes / no / maybe / partly / conflicting / unknown,
    /// or the items a wh-question asks for, with the edges, sources and inference rules that decided each answer.
    /// Nothing is written unless Reinforce is set (and then only SuccessfulUse on the deciding edges).
    /// </summary>
    [HttpPost("ask")]
    public async Task<IActionResult> Ask([FromBody] AskRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Question)) return BadRequest("question is required");
        return Ok(await _answerer.AskAsync(request));
    }

    /// <summary>Checks statements against the graph without writing them: supported, contradicted, new (and why).</summary>
    [HttpPost("check")]
    public async Task<IActionResult> Check([FromBody] CheckRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Text)) return BadRequest("text is required");
        return Ok(await _answerer.CheckAsync(request));
    }

    [HttpGet("has/{personName}")]
    public async Task<IActionResult> GetHas(string personName)
    {
        var result = await _queryService.GetHasAsync(personName);
        return Ok(result);
    }

    [HttpGet("descriptors/{thingName}")]
    public async Task<IActionResult> GetDescriptors(string thingName)
    {
        var result = await _queryService.GetDescriptorsAsync(thingName);
        return Ok(result);
    }

    [HttpGet("hairColor/{name}")]
    public async Task<IActionResult> GetHairColor(string name)
    {
        var result = await _queryService.GetHairColorAsync(name);
        return Ok(result);
    }

    [HttpGet("stories/{name}")]
    public async Task<IActionResult> GetStoryInstances(string name)
    {
        var result = await _queryService.GetStoryInstancesAsync(name);
        return Ok(result);
    }

    [HttpGet("story/{storyInstanceId}")]
    public async Task<IActionResult> GetGroundingPayload(string storyInstanceId)
    {
        var result = await _queryService.BuildGroundingPayloadAsync(storyInstanceId);
        return Ok(result);
    }

    /// <summary>Grounding context for an LLM prompt: the facts most activated by the prompt's concepts, with confidence and sources.</summary>
    [HttpPost("context")]
    public async Task<IActionResult> BuildContext([FromBody] ContextRequest request)
    {
        var result = await _queryService.BuildContextAsync(request.Text, request.Depth, request.Threshold, request.MaxFacts);
        return Ok(result);
    }

    [HttpGet("about/{name}")]
    public async Task<IActionResult> GetKnowledgeAbout(string name)
    {
        var result = await _queryService.GetKnowledgeAboutAsync(name);
        return Ok(result);
    }

    [HttpGet("associations/{name}")]
    public async Task<IActionResult> GetStrongestAssociations(string name, [FromQuery] int top = 10)
    {
        var result = await _queryService.GetStrongestAssociationsAsync(name, top);
        return Ok(result);
    }

    [HttpGet("suspect")]
    public async Task<IActionResult> GetHighStrengthLowConfidence(
        [FromQuery] double minStrength = 0.7, [FromQuery] double maxConfidence = 0.5, [FromQuery] int limit = 20)
    {
        var result = await _queryService.GetHighStrengthLowConfidenceAsync(minStrength, maxConfidence, limit);
        return Ok(result);
    }

    [HttpGet("activate")]
    public async Task<IActionResult> Activate(
        [FromQuery] string seeds, [FromQuery] int depth = 2, [FromQuery] double threshold = 0.01, [FromQuery] string? types = null)
    {
        var edgeTypes = types?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = await _queryService.ActivateAsync(
            seeds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), depth, threshold, edgeTypes);
        return Ok(result);
    }

    [HttpPost("feedback")]
    public async Task<IActionResult> RecordSuccessfulUse([FromBody] SuccessfulUseRequest request)
    {
        var result = await _queryService.RecordSuccessfulUseAsync(request.From, request.Type, request.To, request.SourceId);
        return result == null ? NotFound() : Ok(result);
    }

    // Add more endpoints as needed
}

public class ContextRequest
{
    public string Text { get; set; } = string.Empty;
    public int Depth { get; set; } = 2;
    public double Threshold { get; set; } = 0.01;
    public int MaxFacts { get; set; } = 25;
}

public class SuccessfulUseRequest
{
    public string From { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public string SourceId { get; set; } = "query";
}
using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

/// <summary>Who goes by a name, and a person putting that right.</summary>
[ApiController]
[Route("api/identity")]
public class IdentityController : ControllerBase
{
    private readonly IdentityService _identities;

    public IdentityController(IdentityService identities) => _identities = identities;

    /// <summary>Everyone known by exactly this name, with what tells them apart.</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string name) =>
        string.IsNullOrWhiteSpace(name) ? BadRequest("Which name?") : Ok(await _identities.ListAsync(name.Trim()));

    /// <summary>"That is somebody else": what was said from that sentence on moves to an entry of its own.</summary>
    [HttpPost("split")]
    public Task<IActionResult> Split([FromBody] SplitRequest request) => Run(() => _identities.SplitAsync(request.EntityId, request.SentenceId, request.By));

    /// <summary>"Those two are the same one."</summary>
    [HttpPost("join")]
    public Task<IActionResult> Join([FromBody] JoinRequest request) => Run(() => _identities.JoinAsync(request.KeepId, request.OtherId, request.By));

    /// <summary>Undoes a join.</summary>
    [HttpPost("separate")]
    public Task<IActionResult> Separate([FromBody] JoinRequest request) => Run(() => _identities.SeparateAsync(request.KeepId, request.OtherId, request.By));

    private async Task<IActionResult> Run(Func<Task<NamedEntity>> change)
    {
        try
        {
            return Ok(await change());
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }
}

public class SplitRequest
{
    public string EntityId { get; set; } = string.Empty;

    /// <summary>The first sentence that was about somebody else; later ones of the same conversation or document go with it.</summary>
    public string SentenceId { get; set; } = string.Empty;
    public string By { get; set; } = "user";
}

public class JoinRequest
{
    public string KeepId { get; set; } = string.Empty;
    public string OtherId { get; set; } = string.Empty;
    public string By { get; set; } = "user";
}

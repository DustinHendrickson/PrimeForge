using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

/// <summary>
/// The sidecar loop: post the user's message before calling the model (put the returned Grounding in the prompt),
/// then post the model's reply (its Grounding lists what memory contradicts).
/// </summary>
[ApiController]
[Route("api/sidecar")]
public class SidecarController : ControllerBase
{
    private readonly ISidecarService _sidecar;

    public SidecarController(ISidecarService sidecar) => _sidecar = sidecar;

    /// <summary>The user's message: statements checked then remembered, questions answered, grounding built.</summary>
    [HttpPost("user")]
    public async Task<IActionResult> UserTurn([FromBody] TurnRequest request) =>
        string.IsNullOrWhiteSpace(request.ConversationId) ? BadRequest("conversationId is required.") : Ok(await _sidecar.ReadUserTurnAsync(request));

    /// <summary>The model's reply: statements checked before anything is written; contradictions held back.</summary>
    [HttpPost("model")]
    public async Task<IActionResult> ModelTurn([FromBody] TurnRequest request) =>
        string.IsNullOrWhiteSpace(request.ConversationId) ? BadRequest("conversationId is required.") : Ok(await _sidecar.ReadModelTurnAsync(request));
}

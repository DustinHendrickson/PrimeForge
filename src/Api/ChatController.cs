using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

/// <summary>The demo chat behind the web interface: chat turns, model settings, and a browsable view of memory.</summary>
[ApiController]
[Route("api")]
public class ChatController : ControllerBase
{
    private readonly ChatService _chat;
    private readonly LibraryService _library;
    private readonly ReviewQueue _queue;

    private readonly InterpretationStore _interpretations;

    public ChatController(ChatService chat, LibraryService library, ReviewQueue queue, InterpretationStore interpretations)
    {
        _interpretations = interpretations;
        _chat = chat;
        _library = library;
        _queue = queue;
    }

    /// <summary>One message: read by PrimeForge, answered by the connected model (if any), whose reply is checked in turn.</summary>
    [HttpPost("chat")]
    public async Task<IActionResult> Send([FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ConversationId)) return BadRequest("conversationId is required.");
        if (string.IsNullOrWhiteSpace(request.Text)) return BadRequest("text is required.");
        return Ok(await _chat.SendAsync(request, cancellationToken));
    }

    /// <summary>Which model the chat talks to. The Claude API key is never returned.</summary>
    [HttpGet("chat/settings")]
    public IActionResult GetSettings() => Ok(_chat.Settings());

    [HttpPost("chat/settings")]
    public IActionResult UpdateSettings([FromBody] LlmSettingsUpdate update)
    {
        try
        {
            return Ok(_chat.UpdateSettings(update));
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }

    /// <summary>The models an Ollama server has pulled (empty when it cannot be reached).</summary>
    [HttpGet("chat/ollama-models")]
    public async Task<IActionResult> OllamaModels([FromQuery] string? url, CancellationToken cancellationToken) =>
        Ok(await _chat.OllamaModelsAsync(url, cancellationToken));

    /// <summary>Every fact in memory, most recently used first, with its sources and confidence.</summary>
    [HttpGet("memory")]
    public async Task<IActionResult> Memory([FromQuery] bool background = false, [FromQuery] int limit = 300, [FromQuery] string? q = null) =>
        Ok(await _chat.MemoryAsync(background, limit, q));

    /// <summary>Forgets everything: facts, conversations, documents read and the review queue (in-memory graph only).</summary>
    [HttpPost("memory/reset")]
    public IActionResult Reset()
    {
        if (!_chat.Reset()) return Conflict("Only a local graph (SQLite or in memory) can be reset from here.");
        _library.Reset();
        _queue.Clear();
        _interpretations.Clear();
        return NoContent();
    }
}

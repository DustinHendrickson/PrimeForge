using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

/// <summary>A person verifying, overruling and reteaching what PrimeForge learned.</summary>
[ApiController]
[Route("api/review")]
public class ReviewController : ControllerBase
{
    private readonly ReviewService _review;

    public ReviewController(ReviewService review) => _review = review;

    /// <summary>Open items: sentences from sources that disagreed with memory.</summary>
    [HttpGet("queue")]
    public async Task<IActionResult> Queue() => Ok(await _review.QueueAsync());

    /// <summary>Sets an item aside without a verdict on its facts.</summary>
    [HttpPost("queue/{id}/dismiss")]
    public IActionResult Dismiss(string id) => _review.Queue.Resolve(id) ? NoContent() : NotFound();

    /// <summary>The reviewer vouches for the fact.</summary>
    [HttpPost("confirm")]
    public Task<IActionResult> Confirm([FromBody] ReviewRequest request) => Run(() => _review.ConfirmAsync(request));

    /// <summary>The fact is wrong: it stops deciding answers and the reviewer's opposite is recorded.</summary>
    [HttpPost("overrule")]
    public Task<IActionResult> Overrule([FromBody] ReviewRequest request) => Run(() => _review.OverruleAsync(request));

    /// <summary>Undoes a confirm or an overrule (or withdraws a reviewer's own claim).</summary>
    [HttpPost("retract")]
    public Task<IActionResult> Retract([FromBody] ReviewRequest request) => Run(() => _review.RetractAsync(request));

    /// <summary>The source never said it: its support is withdrawn and the sentence kept as a misread example.</summary>
    [HttpPost("misread")]
    public Task<IActionResult> Misread([FromBody] ReviewRequest request) => Run(() => _review.MisreadAsync(request));

    /// <summary>The reviewer's own sentences, checked against memory and remembered at the reviewer's reliability.</summary>
    [HttpPost("teach")]
    public async Task<IActionResult> Teach([FromBody] TeachRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Text)) return BadRequest("text is required.");
        return Ok(await _review.TeachAsync(request.Text, request.Reviewer));
    }

    /// <summary>Facts reviewers marked as misread, with the sentences and scripts behind them.</summary>
    [HttpGet("misreads")]
    public IActionResult Misreads() => Ok(_review.Misreads());

    private async Task<IActionResult> Run(Func<Task<ReviewResult>> action)
    {
        try
        {
            return Ok(await action());
        }
        catch (KeyNotFoundException e)
        {
            return NotFound(e.Message);
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }
}

public class TeachRequest
{
    public string Text { get; set; } = string.Empty;
    public string? Reviewer { get; set; }
}

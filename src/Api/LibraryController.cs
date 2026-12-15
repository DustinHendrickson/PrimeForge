using Microsoft.AspNetCore.Mvc;

namespace PrimeForge;

/// <summary>Learning by reading: vetted sources, documents read from them, and the sentences PrimeForge could not use yet.</summary>
[ApiController]
[Route("api/library")]
public class LibraryController : ControllerBase
{
    private readonly LibraryService _library;
    private readonly ReviewService _review;
    private readonly MediaWikiClient _wiki;

    public LibraryController(LibraryService library, ReviewService review, MediaWikiClient wiki)
    {
        _library = library;
        _review = review;
        _wiki = wiki;
    }

    /// <summary>The sources PrimeForge can learn from, with their licenses, vetting and reliability.</summary>
    [HttpGet("sources")]
    public IActionResult Sources() => Ok(_library.Catalog.All());

    /// <summary>Adds a source (or edits one). To change only how far it is trusted, use sources/{id}/reliability.</summary>
    [HttpPost("sources")]
    public IActionResult SaveSource([FromBody] KnowledgeSource source)
    {
        try
        {
            source.BuiltIn = false;
            return Ok(_library.Catalog.Save(source));
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }

    /// <summary>How far a source is trusted, everywhere: every fact it supports is re-weighed.</summary>
    [HttpPost("sources/{id}/reliability")]
    public async Task<IActionResult> SetReliability(string id, [FromBody] ReliabilityUpdate update)
    {
        try
        {
            var changed = await _review.SetSourceReliabilityAsync(id, update.Reliability);
            return Ok(new { source = _library.Catalog.Find(id), factsChanged = changed });
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }

    /// <summary>Reads a document (pasted text) from a source: what it understands is learned, the rest reported.</summary>
    [HttpPost("read")]
    public async Task<IActionResult> Read([FromBody] DocumentRequest request)
    {
        try
        {
            return Ok(await _library.ReadAsync(request));
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }

    /// <summary>Fetches an article by title from a source that can fetch (Simple English Wikipedia, Wikijunior) and reads it.</summary>
    [HttpPost("fetch")]
    public async Task<IActionResult> Fetch([FromBody] FetchRequest request, CancellationToken cancellationToken)
    {
        var source = _library.Catalog.Find(request.SourceId);
        if (source == null) return BadRequest($"Unknown source '{request.SourceId}'.");
        if (!MediaWikiClient.CanFetch(source.Fetcher)) return BadRequest($"{source.Name} cannot be fetched by title: paste its text instead.");
        try
        {
            var article = await _wiki.FetchAsync(source.Fetcher!, request.Title, cancellationToken);
            return Ok(await _library.ReadAsync(new DocumentRequest
            {
                SourceId = source.Id, Title = article.Title, Url = article.Url, Text = article.Text,
                Strictness = request.Strictness, MaxSentences = request.MaxSentences
            }));
        }
        catch (LibraryFetchException e)
        {
            return StatusCode(StatusCodes.Status502BadGateway, e.Message);
        }
        catch (ArgumentException e)
        {
            return BadRequest(e.Message);
        }
    }

    /// <summary>Documents read so far, newest first (sentences left out; ask for one document to see them).</summary>
    [HttpGet("documents")]
    public IActionResult Documents() => Ok(_library.Documents().Select(d => new
    {
        d.Id, d.SourceId, d.SourceName, d.Title, d.Url, d.License, d.Strictness, d.ReadAt, d.Summary
    }));

    [HttpGet("documents/{id}")]
    public IActionResult Document(string id) => _library.Document(id) is { } report ? Ok(report) : NotFound();

    /// <summary>What the reader could not use, grouped by reason: where new Prime Scripts and molecules are needed.</summary>
    [HttpGet("gaps")]
    public IActionResult Gaps() => Ok(_library.Gaps());
}

public class ReliabilityUpdate
{
    public double Reliability { get; set; }
}

public class FetchRequest
{
    public string SourceId { get; set; } = "simple-wikipedia";
    public string Title { get; set; } = string.Empty;
    public string Strictness { get; set; } = "strict";
    public int MaxSentences { get; set; } = 400;
}

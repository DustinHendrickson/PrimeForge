namespace PrimeForge;

public class ProvenanceInfo
{
    public string ScriptId { get; set; } = string.Empty;
    public string RuleId { get; set; } = string.Empty;
    public string SentenceId { get; set; } = string.Empty;
    public string ParseNodeId { get; set; } = string.Empty;
    public string RgNodeId { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    /// <summary>When the fact held, as the sentence tells it; null = when it was said. (Timestamp above is when it was read.)</summary>
    public FactTime? When { get; set; }

    /// <summary>The document the sentence was read from (a library reading), with its title and address; null for chat.</summary>
    public string? DocumentId { get; set; }
    public string? DocumentTitle { get; set; }
    public string? DocumentUrl { get; set; }

    public ProvenanceInfo WithDocument(DocumentRef? document) => document == null ? this : new ProvenanceInfo
    {
        ScriptId = ScriptId, RuleId = RuleId, SentenceId = SentenceId, ParseNodeId = ParseNodeId, RgNodeId = RgNodeId, Timestamp = Timestamp, When = When,
        DocumentId = document.Id, DocumentTitle = document.Title, DocumentUrl = document.Url
    };
}

/// <summary>Where a library reading came from: recorded on every fact it wrote, so a reviewer can go back to the text.</summary>
public record DocumentRef(string Id, string Title, string? Url);

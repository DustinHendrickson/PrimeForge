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

    /// <summary>Set when the sentence could be read more than one way and a person chose: which interpretation, and who.</summary>
    public string? InterpretationId { get; set; }
    public string? ChosenBy { get; set; }

    /// <summary>What was taken for granted to read it: "Dustin: the only Dustin known". Null when nothing was.</summary>
    public string? Assumed { get; set; }

    /// <summary>The entry this was said of before a person said the two are the same one.</summary>
    public string? JoinedFrom { get; set; }

    public ProvenanceInfo WithDocument(DocumentRef? document)
    {
        if (document == null) return this;
        var copy = (ProvenanceInfo)MemberwiseClone();
        (copy.DocumentId, copy.DocumentTitle, copy.DocumentUrl) = (document.Id, document.Title, document.Url);
        return copy;
    }
}

/// <summary>Where a library reading came from: recorded on every fact it wrote, so a reviewer can go back to the text.</summary>
public record DocumentRef(string Id, string Title, string? Url);

namespace PrimeForge;

public class ProvenanceInfo
{
    public string ScriptId { get; set; } = string.Empty;
    public string RuleId { get; set; } = string.Empty;
    public string SentenceId { get; set; } = string.Empty;
    public string ParseNodeId { get; set; } = string.Empty;
    public string RgNodeId { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}
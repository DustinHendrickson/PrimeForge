namespace PrimeForge;

public class DescriptorFact
{
    public string ThingName { get; set; } = string.Empty;
    public string Desc { get; set; } = string.Empty;
}

public class IsFact
{
    public string Subject { get; set; } = string.Empty;
    public string Complement { get; set; } = string.Empty;
}

public class FactWithProvenance
{
    public TripleFact Fact { get; set; } = new();
    public ProvenanceInfo Provenance { get; set; } = new();
}

public class AmbiguousFact
{
    public string Description { get; set; } = string.Empty;
}

public class GroundingPayload
{
    public List<FactWithProvenance> Facts { get; set; } = new();
    public string StoryInstance { get; set; } = string.Empty;
    public List<ProvenanceInfo> Provenance { get; set; } = new();
    public string Confidence { get; set; } = "deterministic";
}

/// <summary>Facts relevant to a prompt, ready to hand to an LLM as grounding context.</summary>
public class GroundingContext
{
    /// <summary>Concept ids mentioned in the prompt (activation seeds).</summary>
    public List<string> Seeds { get; set; } = new();

    public List<ActivatedNode> Activated { get; set; } = new();
    public List<GroundedFact> Facts { get; set; } = new();
}

public class GroundedFact
{
    /// <summary>Prime Story Storage line: TYPE: {from, to}.</summary>
    public string Line { get; set; } = string.Empty;
    public string EdgeId { get; set; } = string.Empty;
    public double Confidence { get; set; }
    public double Strength { get; set; }
    public List<string> Sources { get; set; } = new();

    /// <summary>Set when the fact changed or is not so now: "until: ...", "since: ...", "in the past". Null = it simply is so.</summary>
    public string? When { get; set; }
}

public interface IQueryService
{
    Task<List<string>> GetHasAsync(string name);
    Task<List<string>> GetDescriptorsAsync(string name);
    Task<string> GetHairColorAsync(string name);
    Task<List<ProvenanceInfo>> GetProvenanceIsAsync(string subject, string complement);
    Task<List<string>> GetStoryInstancesAsync(string name);
    Task<List<TripleFact>> GetFactsInStoryAsync(string storyInstanceId);
    Task<GroundingPayload> BuildGroundingPayloadAsync(string storyInstanceId);

    // Reinforced semantic edges
    Task<IReadOnlyList<EdgeFact>> GetKnowledgeAboutAsync(string name);
    Task<IReadOnlyList<EdgeFact>> GetStrongestAssociationsAsync(string name, int topN);
    Task<IReadOnlyList<EdgeFact>> GetHighStrengthLowConfidenceAsync(double minRetrievalProbability, double maxConfidence, int limit);
    Task<IReadOnlyList<ActivatedNode>> ActivateAsync(IEnumerable<string> seedNames, int maxDepth, double threshold, IReadOnlyCollection<string>? edgeTypes);

    /// <summary>Records that an edge helped answer a query (SuccessfulUse). Returns null if the edge does not exist.</summary>
    Task<EdgeReinforcementResult?> RecordSuccessfulUseAsync(string fromName, string type, string toName, string sourceId);

    /// <summary>Reads a prompt (without storing it), spreads activation from its concepts, and returns the facts worth grounding on.</summary>
    Task<GroundingContext> BuildContextAsync(string text, int maxDepth = 2, double threshold = 0.01, int maxFacts = 25);

    /// <summary>The same, from sentences already read (in a live conversation, so pronouns and "the dog" mean what they meant there).</summary>
    Task<GroundingContext> BuildContextAsync(IReadOnlyList<SentenceReading> sentences, int maxDepth = 2, double threshold = 0.01, int maxFacts = 25);
}

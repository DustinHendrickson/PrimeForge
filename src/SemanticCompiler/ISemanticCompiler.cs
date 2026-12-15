namespace PrimeForge;

public class SemanticResult
{
    public List<TripleFact> Triples { get; set; } = new();

    /// <summary>The main clause's story instance.</summary>
    public StoryInstance Story { get; set; } = new();

    /// <summary>Every clause's story instance (main clause first).</summary>
    public List<StoryInstance> Stories { get; set; } = new();

    /// <summary>Every pronoun and demonstrative in the sentence and what it was taken to mean (for judging a reading).</summary>
    public List<PronounResolution> Pronouns { get; set; } = new();

    /// <summary>Prime Story Storage rendering: one "TYPE: {Subject, Object}" line per fact.</summary>
    public List<string> ToStoryStorage() => Triples.Select(t => t.ToString()).ToList();
}

/// <summary>"they" → penguin: how one pronoun was read.</summary>
public record PronounResolution(string Word, string NodeId, string Name, string Resolution);

public class TripleFact
{
    public string Type { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Object { get; set; } = string.Empty;

    /// <summary>Graph node ids; when null the id is derived from the name (SemanticNode.BuildId).</summary>
    public string? SubjectId { get; set; }
    public string? ObjectId { get; set; }

    public string? Complement { get; set; }
    public EdgeScope SubjectScope { get; set; } = EdgeScope.Typical;
    public EdgeScope ObjectScope { get; set; } = EdgeScope.Typical;
    public Dictionary<string, string> Metadata { get; set; } = new();
    public ProvenanceInfo Provenance { get; set; } = new();

    public string ResolvedSubjectId => SubjectId ?? SemanticNode.BuildId(Subject);
    public string ResolvedObjectId => ObjectId ?? SemanticNode.BuildId(Object);

    /// <summary>True for edges that hang off a StoryInstance node (roles, links), as opposed to facts between concepts.</summary>
    public bool IsStoryEdge => ResolvedSubjectId.StartsWith("story:", StringComparison.Ordinal);

    public override string ToString() => $"{Type}: {{{Subject}, {Object}}}";
}

public interface ISemanticCompiler
{
    SemanticResult Compile(RgTreeDto rgTree);

    /// <summary>Compiles one sentence within a discourse, so referents and pronouns carry across sentences.</summary>
    SemanticResult Compile(RgTreeDto rgTree, DiscourseContext discourse);
}

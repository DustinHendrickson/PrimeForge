namespace PrimeForge;

public class GroundingPayloadBuilder : IGroundingPayloadBuilder
{
    public GroundingPayload Build(SemanticResult result, List<ProvenanceInfo> provenanceInfos)
    {
        return new GroundingPayload
        {
            Facts = result.Triples.Select(t => new FactWithProvenance { Fact = t, Provenance = t.Provenance }).ToList(),
            StoryInstance = result.Story.InstanceId,
            Provenance = provenanceInfos,
            Confidence = "deterministic"
        };
    }
}
namespace PrimeForge;

public interface IGroundingPayloadBuilder
{
    GroundingPayload Build(SemanticResult result, List<ProvenanceInfo> provenanceInfos);
}
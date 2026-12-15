namespace PrimeForge;

public interface IProvenanceRecorder
{
    void Record(ProvenanceInfo provenance, string actionDescription);
}
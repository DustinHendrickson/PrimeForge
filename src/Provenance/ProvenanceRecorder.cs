namespace PrimeForge;

public class ProvenanceRecorder : IProvenanceRecorder
{
    public void Record(ProvenanceInfo provenance, string actionDescription)
    {
        // Stub: log or store provenance
        Console.WriteLine($"Recording provenance: {actionDescription} at {provenance.Timestamp}");
    }
}
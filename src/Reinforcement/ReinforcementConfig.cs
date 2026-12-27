namespace PrimeForge;

/// <summary>
/// Every tunable constant used by reinforcement, decay, confidence and spreading activation.
/// </summary>
public class ReinforcementConfig
{
    // --- Signal weights: how much one event of each kind adds to the base-level sum ---
    public double AssertionWeight { get; set; } = 1.0;
    public double CoOccurrenceWeight { get; set; } = 0.3;
    public double SuccessfulUseWeight { get; set; } = 0.5;

    /// <summary>
    /// Fraction of an Instance reinforcement that also reinforces the matching Typical edge.
    /// </summary>
    public double GeneralizationRate { get; set; } = 0.25;

    // --- ACT-R base-level activation: A = ln(sum_j w_j * t_j^-d) ---
    /// <summary>Decay exponent d.</summary>
    public double DecayRate { get; set; } = 0.5;

    /// <summary>Unit in which t_j is measured.</summary>
    public TimeSpan DecayTimeUnit { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Ages below this (in DecayTimeUnit) are clamped, so a brand-new access contributes w * MinAge^-d.</summary>
    public double MinAgeUnits { get; set; } = 1.0;

    /// <summary>
    /// Max access events kept verbatim per edge. Older events are folded into an aggregate
    /// and approximated with Petrov's (2006) hybrid formula.
    /// </summary>
    public int MaxAccessHistory { get; set; } = 50;

    // --- Retrieval probability: P = 1 / (1 + e^(-(A - tau) / s)) ---
    public double RetrievalThreshold { get; set; } = 0.0;
    public double RetrievalNoise { get; set; } = 1.0;

    // --- Spreading activation ---
    /// <summary>Multiplier applied per hop, on top of the edge's retrieval probability.</summary>
    public double SpreadHopDecay { get; set; } = 0.5;
    /// <summary>How many things a conversation keeps in focus at once (Miller: seven, plus or minus two).</summary>
    public int FocusCapacity { get; set; } = Focus.DefaultCapacity;

    public double SeedActivation { get; set; } = 1.0;

    /// <summary>
    /// Hub concepts that receive activation but never pass it on. The substantive primes link almost every concept
    /// (everything is a kind of something), so spreading through them would make every node related to every other.
    /// </summary>
    public HashSet<string> NonPropagatingNodes { get; set; } = new(StringComparer.Ordinal)
    {
        "something", "someone", "people", "body", "words", "place", "time", "now", "world", "weather"
    };

    /// <summary>Reliability used when a source does not specify one.</summary>
    public double DefaultSourceReliability { get; set; } = 0.6;

    // --- Default reliability per reader role (an LLM restating itself must not look like evidence) ---
    public double UserReliability { get; set; } = 0.7;
    public double DocumentReliability { get; set; } = 0.8;
    public double SystemReliability { get; set; } = 0.9;
    public double LlmReliability { get; set; } = 0.2;

    /// <summary>A person checking memory on purpose (confirming, overruling, reteaching): the strongest voice there is.</summary>
    public double ReviewerReliability { get; set; } = 0.95;

    /// <summary>
    /// Evidence leaning on an edge below this confidence (an LLM restating itself, at LlmReliability) decides an answer
    /// only when nothing stronger bears on the question. Otherwise it is returned as context, ruled "outweighed", so a
    /// weak claim about Pingu cannot override what a user said about penguins.
    /// </summary>
    public double DecidingReliability { get; set; } = 0.5;

    public double ReliabilityFor(string role) => role.ToLowerInvariant() switch
    {
        "user" => UserReliability,
        "document" => DocumentReliability,
        "system" => SystemReliability,
        "reviewer" => ReviewerReliability,
        "llm" or "assistant" => LlmReliability,
        _ => DefaultSourceReliability
    };

    public double WeightFor(ReinforcementSignal signal) => signal switch
    {
        ReinforcementSignal.Assertion => AssertionWeight,
        ReinforcementSignal.CoOccurrence => CoOccurrenceWeight,
        ReinforcementSignal.SuccessfulUse => SuccessfulUseWeight,
        // Generalization has no fixed weight: it is GeneralizationRate * the originating event's weight
        _ => throw new ArgumentOutOfRangeException(nameof(signal), signal, "Signal has no fixed weight")
    };
}

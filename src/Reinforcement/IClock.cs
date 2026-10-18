namespace PrimeForge;

/// <summary>
/// Injectable time source so reinforcement and decay math is deterministic in tests.
/// </summary>
public interface IClock
{
    DateTime UtcNow { get; }
}

public class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>
/// Manually advanced clock for deterministic tests and replays.
/// </summary>
public class ManualClock : IClock
{
    public ManualClock(DateTime start)
    {
        UtcNow = DateTime.SpecifyKind(start, DateTimeKind.Utc);
    }

    public DateTime UtcNow { get; private set; }

    public void Advance(TimeSpan by) => UtcNow = UtcNow.Add(by);
}

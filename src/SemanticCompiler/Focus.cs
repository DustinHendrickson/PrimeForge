namespace PrimeForge;

/// <summary>
/// What a conversation is attending to: a handful of things, each standing for everything known about it. Being mentioned
/// brings a thing forward, every sentence that goes by lets the rest fade, and the faintest gives up its place when the
/// slots are full. Nothing is forgotten by that: it is still in memory, it is just not what is being talked about.
/// Focus says who or what is meant. It never says what is true.
/// </summary>
public class Focus
{
    /// <summary>Miller's "seven, plus or minus two".</summary>
    public const int DefaultCapacity = 7;

    private const double Fade = 0.7;
    private const double Faintest = 0.05;
    private const double Strongest = 2.0;

    private readonly List<FocusSlot> _slots = new();

    public Focus(int capacity = DefaultCapacity) => Capacity = Math.Max(1, capacity);

    public int Capacity { get; private set; }

    /// <summary>Most attended first.</summary>
    public IReadOnlyList<FocusSlot> Slots => _slots.OrderByDescending(s => s.Activation).ThenByDescending(s => s.LastSentence)
        .ThenBy(s => s.Id, StringComparer.Ordinal).ToList();

    public FocusSlot? Find(string id) => _slots.FirstOrDefault(s => s.Id == id);

    public double Of(string id) => Find(id)?.Activation ?? 0;

    /// <summary>A sentence goes by.</summary>
    public void Next()
    {
        foreach (var slot in _slots) slot.Activation *= Fade;
        _slots.RemoveAll(s => s.Activation < Faintest);
    }

    public void Touch(string id, string name, double amount, int sentence)
    {
        var slot = Find(id);
        if (slot == null) _slots.Add(slot = new FocusSlot { Id = id, Name = name });
        slot.Activation = Math.Min(Strongest, slot.Activation + amount);
        slot.LastSentence = sentence;
        while (_slots.Count > Capacity) _slots.Remove(Slots.Last(s => s.Id != id));
    }

    /// <summary>It was not what was meant after all.</summary>
    public void Release(string id, double amount)
    {
        if (Find(id) is not { } slot) return;
        slot.Activation -= amount;
        if (slot.Activation < Faintest) _slots.Remove(slot);
    }

    public void Rename(string from, string to)
    {
        if (Find(from) is not { } slot) return;
        _slots.Remove(slot);
        Touch(to, slot.Name, slot.Activation, slot.LastSentence);
    }

    public Focus Copy()
    {
        var copy = new Focus(Capacity);
        copy._slots.AddRange(_slots.Select(s => new FocusSlot { Id = s.Id, Name = s.Name, Activation = s.Activation, LastSentence = s.LastSentence }));
        return copy;
    }

    public void Resize(int capacity) => Capacity = Math.Max(1, capacity);
}

public class FocusSlot
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public double Activation { get; set; }

    /// <summary>The number of the sentence that last mentioned it.</summary>
    public int LastSentence { get; set; }
}

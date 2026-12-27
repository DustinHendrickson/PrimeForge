using System.Collections.Concurrent;
using System.Text.Json;

namespace PrimeForge;

/// <summary>
/// The sentences whose reading was not settled when they were read. Kept in memory and, given a file, in a log beside
/// the graph: one JSON line per change, the last line for an id being its present state.
/// </summary>
public class InterpretationStore
{
    private readonly ConcurrentDictionary<string, Interpretation> _items = new(StringComparer.Ordinal);
    private readonly string? _file;
    private readonly object _write = new();

    public InterpretationStore(string? file = null)
    {
        _file = file;
        if (file == null || !File.Exists(file)) return;
        // Close a line a crash cut short, or the next one would be lost with it
        if (File.ReadAllText(file) is { Length: > 0 } text && text[^1] != '\n') File.AppendAllText(file, "\n");
        foreach (var line in File.ReadLines(file).Where(l => l.Length > 0))
        {
            try
            {
                if (JsonSerializer.Deserialize<Interpretation>(line) is { Id.Length: > 0 } item) _items[item.Id] = item;
            }
            catch (JsonException)
            {
                // A line cut short by a crash loses that one change, not the file
            }
        }
    }

    public void Save(Interpretation item)
    {
        lock (_write)
        {
            _items[item.Id] = item;
            if (_file == null) return;
            if (Path.GetDirectoryName(_file) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.AppendAllText(_file, JsonSerializer.Serialize(item) + "\n");
        }
    }

    public Interpretation? Find(string id) => _items.GetValueOrDefault(id);

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<Interpretation> All() => _items.Values.OrderBy(i => i.RecordedAt).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();

    public IReadOnlyList<Interpretation> Open() => All().Where(i => i.IsOpen).ToList();

    public void Clear()
    {
        lock (_write)
        {
            _items.Clear();
            if (_file != null) File.Delete(_file);
        }
    }
}

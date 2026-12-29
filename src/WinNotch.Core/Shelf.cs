namespace WinNotch.Core;

/// <summary>Holds references to files. It never copies, moves or deletes the files themselves.</summary>
public sealed class Shelf
{
    public const int Capacity = 50;
    private readonly JsonStore<List<string>> _store;
    private readonly List<string> _paths;

    public Shelf(JsonStore<List<string>> store)
    {
        _store = store;
        _paths = store.Load().Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(Capacity).ToList();
    }

    public IReadOnlyList<string> Paths => _paths;
    public event Action? Changed;

    public void Add(IEnumerable<string> paths)
    {
        var added = false;
        foreach (var p in paths)
        {
            if (_paths.Count >= Capacity) break;
            if (string.IsNullOrWhiteSpace(p) || _paths.Contains(p, StringComparer.OrdinalIgnoreCase)) continue;
            _paths.Add(p);
            added = true;
        }
        if (added) Save();
    }

    public void Remove(string path)
    {
        if (_paths.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0) Save();
    }

    public void Clear()
    {
        if (_paths.Count == 0) return;
        _paths.Clear();
        Save();
    }

    private void Save() { _store.Save(_paths); Changed?.Invoke(); }
}

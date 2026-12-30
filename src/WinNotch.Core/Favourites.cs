namespace WinNotch.Core;

/// <param name="Target">Anything Windows can open: a program, file, folder, or shell:AppsFolder\ and an app's id.</param>
public sealed record Favourite(string Name, string Target);

/// <summary>The apps on the favourites page, in the order they were added.</summary>
public sealed class Favourites
{
    public const int Capacity = 24;
    private readonly JsonStore<List<Favourite>> _store;
    private readonly List<Favourite> _items;

    public Favourites(JsonStore<List<Favourite>> store)
    {
        _store = store;
        // The file can be edited by hand, so leave out entries that are incomplete.
        _items = store.Load().Where(f => !string.IsNullOrWhiteSpace(f?.Target) && !string.IsNullOrWhiteSpace(f.Name))
            .DistinctBy(f => f.Target, StringComparer.OrdinalIgnoreCase).Take(Capacity).ToList();
    }

    public IReadOnlyList<Favourite> Items => _items;
    public bool Full => _items.Count >= Capacity;
    public event Action? Changed;

    public bool Has(string target) => _items.Any(f => Same(f, target));

    public bool Add(Favourite favourite)
    {
        if (Full || string.IsNullOrWhiteSpace(favourite.Target) || string.IsNullOrWhiteSpace(favourite.Name) || Has(favourite.Target)) return false;
        _items.Add(favourite);
        Save();
        return true;
    }

    public void Remove(string target) { if (_items.RemoveAll(f => Same(f, target)) > 0) Save(); }

    private static bool Same(Favourite f, string target) => string.Equals(f.Target, target, StringComparison.OrdinalIgnoreCase);
    private void Save() { _store.Save(_items); Changed?.Invoke(); }
}

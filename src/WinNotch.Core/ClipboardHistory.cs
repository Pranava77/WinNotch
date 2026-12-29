namespace WinNotch.Core;

public enum ClipKind { Text, Image, Files }

public sealed record ClipEntry(ClipKind Kind, string Key, string Label, object Payload, long Bytes);

/// <summary>Most recent first, no duplicates, limited by count and by memory. Kept in memory only.</summary>
public sealed class ClipboardHistory(int maxItems = 30, long maxBytes = 64L * 1024 * 1024)
{
    private readonly List<ClipEntry> _items = [];
    public IReadOnlyList<ClipEntry> Items => _items;
    public event Action? Changed;

    public void Add(ClipEntry entry)
    {
        if (entry.Bytes > maxBytes) return;
        if (_items.Count > 0 && Same(_items[0], entry)) return;
        _items.RemoveAll(e => Same(e, entry));
        _items.Insert(0, entry);
        while (_items.Count > maxItems || _items.Sum(e => e.Bytes) > maxBytes) _items.RemoveAt(_items.Count - 1);
        Changed?.Invoke();
    }

    public void Remove(ClipEntry entry) { if (_items.Remove(entry)) Changed?.Invoke(); }

    public void Clear()
    {
        if (_items.Count == 0) return;
        _items.Clear();
        Changed?.Invoke();
    }

    private static bool Same(ClipEntry a, ClipEntry b) => a.Kind == b.Kind && a.Key == b.Key;
}

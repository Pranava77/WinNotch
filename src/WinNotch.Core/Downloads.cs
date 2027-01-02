namespace WinNotch.Core;

/// <summary>A file that a browser is writing.</summary>
public sealed class Download(string path, string name, DateTime now)
{
    public string Path => path;
    /// <summary>What it will be called, or null while the browser keeps that to itself.</summary>
    public string? Name => name.Length == 0 ? null : name;
    public long Bytes { get; internal set; }
    public double BytesPerSecond { get; internal set; }
    internal DateTime Moved = now, Measured = now;
    internal bool Growing;
}

/// <summary>
/// Follows browser downloads by the temporary files they leave in the Downloads folder: ".crdownload" for Chrome, Edge and
/// other Chromium browsers, ".part" for Firefox. The size is known, but not how much is still to come: only the browser knows that.
/// The owner passes on what happens in the folder, and calls <see cref="Measure"/> now and then while <see cref="Any"/> is true.
/// </summary>
public sealed class Downloads(Func<DateTime>? utcNow = null)
{
    private static readonly string[] Endings = [".crdownload", ".part", ".opdownload"];
    private static readonly TimeSpan Stalled = TimeSpan.FromSeconds(8);
    private readonly Func<DateTime> _now = utcNow ?? (() => DateTime.UtcNow);
    private readonly List<Download> _all = [];

    public bool Any => _all.Count > 0;
    public int Count => _all.Count(d => d.Growing);
    /// <summary>The newest one that is getting bigger. Null while everything is paused.</summary>
    public Download? Current => _all.LastOrDefault(d => d.Growing);

    /// <summary>What the ones that are getting bigger add up to.</summary>
    public long Bytes => _all.Where(d => d.Growing).Sum(d => d.Bytes);
    public double BytesPerSecond => _all.Where(d => d.Growing).Sum(d => d.BytesPerSecond);

    public event Action<Download>? Started;
    /// <summary>The finished file, and its size.</summary>
    public event Action<string, long>? Finished;

    public static bool IsPartial(string path) => Endings.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static string NameOf(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        // Chrome calls it "Unconfirmed 123456" until it has decided that the file is safe to keep.
        return name.StartsWith("Unconfirmed ", StringComparison.Ordinal) ? "" : name;
    }

    /// <summary>A file appeared or changed.</summary>
    public void Touched(string path)
    {
        if (IsPartial(path) && Find(path) is null) _all.Add(new(path, NameOf(path), _now()));
    }

    /// <param name="sizeOf">The size of a file, or null when it is not there.</param>
    public void Renamed(string from, string to, Func<string, long?> sizeOf)
    {
        if (Find(from) is not { } old) { Touched(to); return; }
        _all.Remove(old);
        if (IsPartial(to))
        {
            _all.Add(new(to, NameOf(to), _now()) { Bytes = old.Bytes, BytesPerSecond = old.BytesPerSecond, Growing = old.Growing, Moved = old.Moved, Measured = old.Measured });
            return;
        }
        Finished?.Invoke(to, sizeOf(to) ?? old.Bytes);
    }

    /// <summary>Cancelled, or the browser cleaned up.</summary>
    public void Deleted(string path) { if (Find(path) is { } d) _all.Remove(d); }

    public void Measure(Func<string, long?> sizeOf)
    {
        var now = _now();
        foreach (var d in _all.ToList())
        {
            if (sizeOf(d.Path) is not { } size) { _all.Remove(d); continue; }
            var seconds = (now - d.Measured).TotalSeconds;
            if (seconds <= 0) continue;
            var speed = Math.Max(0, size - d.Bytes) / seconds;
            var grew = size > d.Bytes;
            // The first measurement may cover what was there before, so it says nothing about the speed.
            d.BytesPerSecond = d.Growing ? d.BytesPerSecond == 0 ? speed : d.BytesPerSecond * 0.7 + speed * 0.3 : 0;
            (d.Bytes, d.Measured) = (size, now);
            if (grew)
            {
                d.Moved = now;
                if (!d.Growing) { d.Growing = true; Started?.Invoke(d); }
            }
            else if (now - d.Moved > Stalled) d.Growing = false;   // paused, or left over from long ago
        }
    }

    private Download? Find(string path) => _all.Find(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase));
}

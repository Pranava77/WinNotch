using System.Globalization;
using System.Text.RegularExpressions;

namespace WinNotch.Core;

public readonly record struct LyricLine(TimeSpan At, string Text);

/// <summary>Time-stamped lyrics in the common LRC format.</summary>
public sealed partial class Lyrics
{
    [GeneratedRegex(@"\[(\d{1,3}):(\d{2}(?:\.\d{1,3})?)\]")] private static partial Regex Stamp();

    private readonly List<LyricLine> _lines;
    private Lyrics(List<LyricLine> lines) => _lines = lines;
    public IReadOnlyList<LyricLine> Lines => _lines;

    /// <summary>Null when the text has no timed lines.</summary>
    public static Lyrics? Parse(string? lrc)
    {
        if (string.IsNullOrWhiteSpace(lrc)) return null;
        var lines = new List<LyricLine>();
        foreach (var raw in lrc.Split('\n'))
        {
            var stamps = Stamp().Matches(raw);
            if (stamps.Count == 0) continue;
            var text = raw[(stamps[^1].Index + stamps[^1].Length)..].Trim();
            foreach (Match m in stamps)   // a repeated line can carry several times
                lines.Add(new(TimeSpan.FromSeconds(int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)), text));
        }
        return lines.Any(l => l.Text.Length > 0) ? new(lines.OrderBy(l => l.At).ToList()) : null;
    }

    /// <summary>The line being sung (empty in the intro and in breaks) and when the next one starts.</summary>
    public (string Text, TimeSpan? NextAt) At(TimeSpan position)
    {
        var next = _lines.FindIndex(l => l.At > position);
        var current = next < 0 ? _lines.Count - 1 : next - 1;
        return (current < 0 ? "" : _lines[current].Text, next < 0 ? null : _lines[next].At);
    }
}

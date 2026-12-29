namespace WinNotch.Core;

public static class Format
{
    /// <summary>Countdown text. Rounds up, so a new 5 minute timer reads 5:00 and it reads 0:00 only at the end.</summary>
    public static string Remaining(TimeSpan t) => Clock((long)Math.Ceiling(Math.Max(0, t.TotalSeconds)));

    /// <summary>Playback position. Rounds down.</summary>
    public static string Position(TimeSpan t) => Clock((long)Math.Max(0, t.TotalSeconds));

    /// <summary>A mark on the timer's ruler: 45, 1 h, 1:05.</summary>
    public static string Mark(int minutes) =>
        minutes < 60 ? $"{minutes}" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60}:{minutes % 60:00}";

    private static string Clock(long s) =>
        s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";

    /// <summary>One line of preview text with runs of whitespace collapsed.</summary>
    public static string Preview(string text, int max = 120)
    {
        var sb = new System.Text.StringBuilder(max + 1);
        var space = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            if (sb.Length >= max) return sb.ToString(0, max).TrimEnd() + "…";
            sb.Append(c);
        }
        return sb.ToString();
    }
}

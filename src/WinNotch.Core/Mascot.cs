namespace WinNotch.Core;

/// <summary>The mascot's reactions, in the order they are drawn on its sheet.</summary>
public enum MascotReaction { Blink, Heart, Sparkle, Surprised, Wink, Bashful, Sleepy, Dizzy, Delighted }

/// <summary>
/// How the mascot looks around. The characters and their behaviour come from page-mascot by Kamran Ahmed
/// (MIT, github.com/nilbuild/page-mascot). A pose is a cell of a 3 by 3 sheet, row by row: 0 looks up and left, 4 straight ahead.
/// </summary>
public static class Mascot
{
    public const int Ahead = 4;
    /// <summary>Closer than this, it looks straight ahead.</summary>
    public const double DeadZone = 70;
    /// <summary>How far past a boundary the pointer has to go, so the head does not flicker on it.</summary>
    private const double Hysteresis = 0.12;

    // Clockwise from the right.
    private static readonly int[] Sectors = [5, 8, 7, 6, 3, 0, 1, 2];

    public static readonly IReadOnlyList<string> Characters =
        ["fox", "cat", "bunny", "bear", "frog", "dino", "hamster", "deer", "astronaut", "gearbot", "chef", "crt"];

    /// <summary>A character that exists, whatever the settings file says.</summary>
    public static string Known(string? id) => id is not null && Characters.Contains(id) ? id : Characters[0];

    public static string NameOf(string id) => id == "crt" ? "CRT" : char.ToUpperInvariant(id[0]) + id[1..];

    /// <summary>The pose for a pointer this far right of and below the mascot.</summary>
    public static int Direction(double dx, double dy, int previous)
    {
        if (Math.Sqrt(dx * dx + dy * dy) < DeadZone) return Ahead;
        const double width = Math.PI / 4;
        var angle = Math.Atan2(dy, dx);
        var current = Array.IndexOf(Sectors, previous);
        if (current >= 0 && Math.Abs(Math.IEEERemainder(angle - current * width, 2 * Math.PI)) <= width / 2 + Hysteresis) return previous;
        return Sectors[((int)Math.Round(angle / width) + 8) % 8];
    }

    /// <summary>The poses a turn passes through, one step at a time: left to right goes by straight ahead, as a head would.</summary>
    public static List<int> Path(int from, int to)
    {
        var steps = new List<int>();
        int column = from % 3, row = from / 3;
        while (column != to % 3 || row != to / 3)
        {
            column += Math.Sign(to % 3 - column);
            row += Math.Sign(to / 3 - row);
            steps.Add(row * 3 + column);
        }
        return steps;
    }
}

/// <summary>Each boop ends in a heart, a sparkle or delight in turn. The fourth within 1.6 seconds makes it dizzy.</summary>
public sealed class BoopCounter
{
    private static readonly MascotReaction[] Payoffs = [MascotReaction.Heart, MascotReaction.Sparkle, MascotReaction.Delighted];
    private readonly List<DateTime> _recent = [];

    public MascotReaction Boop(DateTime now)
    {
        _recent.RemoveAll(t => (now - t).TotalSeconds >= 1.6);
        _recent.Add(now);
        if (_recent.Count < 4) return Payoffs[_recent.Count - 1];
        _recent.Clear();
        return MascotReaction.Dizzy;
    }
}

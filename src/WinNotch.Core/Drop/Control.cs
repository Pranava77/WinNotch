using System.Buffers.Binary;

namespace WinNotch.Core.Drop;

public enum ControlKind : byte { Enter = 1, Move = 2, Button = 3, Scroll = 4, Key = 5, Leave = 6, Ping = 7 }

/// <summary>One thing the Mac's mouse or keyboard did. See PROTOCOL.md for the bytes.</summary>
/// <param name="Id">Enter: numbers this visit, so that a late answer about an older one can be told apart.</param>
/// <param name="FromRight">Enter: the pointer comes in at the PC's right edge instead of its left.</param>
/// <param name="At">Enter: how far down that edge, from 0 to 1.</param>
/// <param name="X">Move: points to the right. Scroll: 120ths of a wheel step to the right.</param>
/// <param name="Y">Move: points down. Scroll: 120ths of a wheel step up.</param>
/// <param name="Code">Button: 0 left, 1 right, 2 middle, 3 back, 4 forward. Key: scan code, with 0xE000 added for an extended key.</param>
public readonly record struct ControlEvent(ControlKind Kind, uint Id = 0, bool FromRight = false, double At = 0, int X = 0, int Y = 0, int Code = 0, bool Down = false)
{
    public static List<ControlEvent> Parse(ReadOnlySpan<byte> body)
    {
        var events = new List<ControlEvent>();
        while (body.Length > 0)
        {
            var kind = (ControlKind)body[0];
            var size = kind switch
            {
                ControlKind.Enter => 8, ControlKind.Move or ControlKind.Scroll => 5, ControlKind.Key => 4, ControlKind.Button => 3,
                ControlKind.Leave or ControlKind.Ping => 1,
                _ => throw new DropProtocolException("Unknown input"),
            };
            if (body.Length < size) throw new DropProtocolException("Input too short");
            var b = body[1..size];
            events.Add(kind switch
            {
                ControlKind.Enter => new(kind, Id: BinaryPrimitives.ReadUInt32BigEndian(b), FromRight: b[4] == 1, At: BinaryPrimitives.ReadUInt16BigEndian(b[5..]) / 65535.0),
                ControlKind.Move or ControlKind.Scroll => new(kind, X: BinaryPrimitives.ReadInt16BigEndian(b), Y: BinaryPrimitives.ReadInt16BigEndian(b[2..])),
                ControlKind.Key => new(kind, Code: BinaryPrimitives.ReadUInt16BigEndian(b), Down: b[2] == 1),
                ControlKind.Button => new(kind, Code: b[0], Down: b[1] == 1),
                _ => new(kind),
            });
            body = body[size..];
        }
        return events;
    }

    /// <summary>What a Mac sends. WinNotch only needs it for its tests.</summary>
    public static byte[] Write(params ControlEvent[] events)
    {
        var all = new List<byte>();
        Span<byte> b = stackalloc byte[8];
        foreach (var e in events)
        {
            b[0] = (byte)e.Kind;
            var size = 1;
            switch (e.Kind)
            {
                case ControlKind.Enter:
                    BinaryPrimitives.WriteUInt32BigEndian(b[1..], e.Id);
                    b[5] = (byte)(e.FromRight ? 1 : 0);
                    BinaryPrimitives.WriteUInt16BigEndian(b[6..], (ushort)Math.Round(e.At * 65535));
                    size = 8;
                    break;
                case ControlKind.Move or ControlKind.Scroll:
                    BinaryPrimitives.WriteInt16BigEndian(b[1..], (short)e.X);
                    BinaryPrimitives.WriteInt16BigEndian(b[3..], (short)e.Y);
                    size = 5;
                    break;
                case ControlKind.Key: BinaryPrimitives.WriteUInt16BigEndian(b[1..], (ushort)e.Code); b[3] = (byte)(e.Down ? 1 : 0); size = 4; break;
                case ControlKind.Button: b[1] = (byte)e.Code; b[2] = (byte)(e.Down ? 1 : 0); size = 3; break;
            }
            all.AddRange(b[..size]);
        }
        return [.. all];
    }
}

/// <summary>
/// Turns a trackpad's many small scroll movements into what the program under the pointer understands. Most scroll by the
/// exact amount. Some take every message as a full step, so they get full steps.
/// </summary>
public sealed class ControlWheel
{
    public const int Step = 120;
    private int _right, _up;

    /// <summary>What to send now, in 120ths of a step. What is too little for a step waits for the next movement.</summary>
    public (int Right, int Up) Add(int right, int up, bool exact) => (Add(ref _right, right, exact), Add(ref _up, up, exact));

    private static int Add(ref int rest, int amount, bool exact)
    {
        // After turning around, what was left over from the other direction would only get in the way.
        if (exact || Math.Sign(rest) == -Math.Sign(amount)) rest = 0;
        if (exact) return amount;
        rest += amount;
        var steps = rest / Step * Step;
        rest -= steps;
        return steps;
    }
}

/// <summary>
/// Evens out scrolling that the Wi-Fi delivers in bursts. What arrived is spread over the longest wait between two arrivals
/// of late, so it lasts until more comes. On a good connection that is next to no delay, on a bad one up to a tenth of a second.
/// </summary>
public sealed class ControlGlide
{
    /// <summary>Time between two calls of <see cref="Next"/>, in milliseconds.</summary>
    public const int Tick = 8;
    private const double Shortest = 16, Longest = 100, Pause = 200;
    private double _right, _up;             // still to do
    private double _perRight, _perUp;       // for each millisecond
    private double _restRight, _restUp;     // parts of a 120th
    private double _spread = 24, _arrived = double.NegativeInfinity, _at;

    public bool Moving => _right != 0 || _up != 0;

    /// <param name="now">In milliseconds, from any clock that only goes forward.</param>
    public void Add(int right, int up, double now)
    {
        if (!Moving) _at = now;
        var gap = now - _arrived;
        _arrived = now;
        // After a pause it is a new movement, and says nothing about the connection.
        if (gap < Pause) _spread = Math.Clamp(Math.Max(gap * 1.15, _spread * 0.99), Shortest, Longest);
        // Turning around starts at once.
        if (Math.Sign(right) == -Math.Sign(_right)) _right = _restRight = 0;
        if (Math.Sign(up) == -Math.Sign(_up)) _up = _restUp = 0;
        (_right, _up) = (_right + right, _up + up);
        (_perRight, _perUp) = (_right / _spread, _up / _spread);
    }

    /// <summary>What to scroll now.</summary>
    public (int Right, int Up) Next(double now)
    {
        var time = Math.Max(0, now - _at);
        _at = now;
        return (Take(ref _right, ref _restRight, _perRight * time), Take(ref _up, ref _restUp, _perUp * time));
    }

    /// <summary>All that is left, for example because a click must not come before it.</summary>
    public (int Right, int Up) Finish() => (Take(ref _right, ref _restRight, _right), Take(ref _up, ref _restUp, _up));

    private static int Take(ref double left, ref double rest, double amount)
    {
        var last = Math.Abs(amount) >= Math.Abs(left);
        if (last) amount = left;
        left -= amount;
        rest += amount;
        // At the end the parts add up to a whole again, but for the rounding of the computer.
        var whole = (int)(last ? Math.Round(rest) : Math.Truncate(rest));
        rest = last ? 0 : rest - whole;
        return whole;
    }
}

/// <param name="Scale">1.5 for a display set to 150%.</param>
public readonly record struct ControlScreen(PixelRect Bounds, double Scale);

/// <summary>Where the Mac's pointer is on the PC's displays, and when it goes back to the Mac.</summary>
public sealed class ControlPointer
{
    /// <summary>How far to push past the edge to go back, in points. It stops the pointer from slipping out by accident.</summary>
    public const double Push = 24;
    private readonly IReadOnlyList<ControlScreen> _screens;
    private readonly bool _fromRight;
    private ControlScreen _screen;
    private double _x, _y, _pushed;

    public ControlPointer(IReadOnlyList<ControlScreen> screens, bool fromRight, double at)
    {
        (_screens, _fromRight) = (screens, fromRight);
        _screen = fromRight ? screens.MaxBy(s => s.Bounds.Right) : screens.MinBy(s => s.Bounds.Left);
        var b = _screen.Bounds;
        _x = fromRight ? b.Right - 2 : b.Left + 1;
        _y = Math.Clamp(b.Top + at * b.Height, b.Top, b.Bottom - 1);
    }

    public int X => (int)Math.Floor(_x);
    public int Y => (int)Math.Floor(_y);
    /// <summary>How far down the edge of its display the pointer is, from 0 to 1.</summary>
    public double At => Math.Clamp((_y - _screen.Bounds.Top) / Math.Max(1, _screen.Bounds.Height - 1), 0, 1);

    /// <summary>Moves by points. True when the pointer was pushed back to the Mac, which never happens while something is dragged.</summary>
    public bool Move(int dx, int dy, bool dragging)
    {
        var (x, y) = (_x + dx * _screen.Scale, _y + dy * _screen.Scale);
        if (Find(x, y) is { } screen) { (_screen, _x, _y, _pushed) = (screen, x, y, 0); return false; }
        var b = _screen.Bounds;
        // Past an edge with nothing behind it. Slide along the edge instead.
        var beyond = _fromRight ? x - (b.Right - 1) : b.Left - x;
        var outward = beyond > 0 && Find(_fromRight ? b.Right : b.Left - 1, Math.Clamp(y, b.Top, b.Bottom - 1)) is null;
        (_x, _y) = (Math.Clamp(x, b.Left, b.Right - 1), Math.Clamp(y, b.Top, b.Bottom - 1));
        _pushed = outward && !dragging ? _pushed + beyond / _screen.Scale : 0;
        return _pushed >= Push;
    }

    /// <summary>Something else moved the pointer.</summary>
    public void Put(int x, int y) { if (Find(x, y) is { } screen) (_screen, _x, _y, _pushed) = (screen, x, y, 0); }

    private ControlScreen? Find(double x, double y)
    {
        foreach (var s in _screens)
            if (x >= s.Bounds.Left && x < s.Bounds.Right && y >= s.Bounds.Top && y < s.Bounds.Bottom) return s;
        return null;
    }
}

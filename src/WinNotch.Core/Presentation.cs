namespace WinNotch.Core;

public enum NotchKind { Hidden, Sliver, Idle, Media, Lyrics, Timer, Hud, Notice, Transfer, Download, Message, Alert, Expanded }

public readonly record struct NotchInputs(
    bool Fullscreen = false,
    bool Expanded = false,
    bool HudActive = false,
    bool TimerFinished = false,
    bool TimerActive = false,
    bool MediaPlaying = false,
    bool OverMaximized = false,
    bool NoticeActive = false,
    bool LyricLine = false,
    bool CaptureInUse = false,
    bool TransferActive = false,
    bool MessageActive = false,
    bool DownloadActive = false);

/// <param name="Satellite">Show the timer in its own circle beside the pill.</param>
public readonly record struct NotchView(NotchKind Kind, bool Satellite);

public readonly record struct NotchSize(double Width, double Height, double Radius);

public static class Presentation
{
    /// <summary>Decides what the notch shows. The first matching rule wins.</summary>
    public static NotchView Choose(in NotchInputs i)
    {
        if (i.Fullscreen) return new(NotchKind.Hidden, false);
        if (i.Expanded) return new(NotchKind.Expanded, false);
        if (i.TimerFinished) return new(NotchKind.Alert, false);
        if (i.MessageActive) return new(NotchKind.Message, false);
        if (i.NoticeActive) return new(NotchKind.Notice, i.TimerActive);
        if (i.HudActive) return new(NotchKind.Hud, i.TimerActive);
        if (i.TransferActive) return new(NotchKind.Transfer, i.TimerActive);
        if (i.MediaPlaying) return new(i.LyricLine ? NotchKind.Lyrics : NotchKind.Media, i.TimerActive);
        // A download can take an hour, so the music keeps its place meanwhile.
        if (i.DownloadActive) return new(NotchKind.Download, i.TimerActive);
        if (i.TimerActive) return new(NotchKind.Timer, false);
        // The strip is too thin for the microphone and camera dots, and those must never be hidden.
        return new(i.OverMaximized && !i.CaptureInUse ? NotchKind.Sliver : NotchKind.Idle, false);
    }

    public static NotchSize SizeOf(NotchKind kind) => kind switch
    {
        NotchKind.Hidden => new(90, 0, 0),
        NotchKind.Sliver => new(100, 6, 3),
        NotchKind.Idle => new(110, 30, 14),
        NotchKind.Media => new(256, 34, 16),
        NotchKind.Lyrics => new(420, 34, 16),
        NotchKind.Notice => new(300, 44, 21),
        NotchKind.Transfer or NotchKind.Download => new(280, 34, 16),
        NotchKind.Message => new(430, 60, 26),
        NotchKind.Timer => new(164, 34, 16),
        NotchKind.Hud => new(270, 40, 19),
        NotchKind.Alert => new(330, 60, 26),
        NotchKind.Expanded => new(600, 192, 32),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The room the mascot takes at the left end of the pill.</summary>
    public const double MascotRoom = 26;
    private const double MascotTile = 124;

    /// <summary>The kinds with room for the mascot in the pill. The strip is too thin and a finished timer and a message need the room for their buttons.</summary>
    public static bool HasMascot(NotchKind kind) => kind is NotchKind.Idle or NotchKind.Media or NotchKind.Lyrics or NotchKind.Notice or NotchKind.Transfer or NotchKind.Download or NotchKind.Timer or NotchKind.Hud;

    /// <summary>The size with room for the mascot in the pill, on the music page, or both.</summary>
    public static NotchSize SizeOf(NotchKind kind, bool pillMascot, bool homeMascot)
    {
        var size = SizeOf(kind);
        if (pillMascot && HasMascot(kind)) return size with { Width = size.Width + MascotRoom };
        if (homeMascot && kind == NotchKind.Expanded) return size with { Width = size.Width + MascotTile };
        return size;
    }
}

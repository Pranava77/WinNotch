namespace WinNotch.Core;

public enum NotchKind { Hidden, Sliver, Idle, Media, Lyrics, Timer, Hud, Notice, Alert, Expanded }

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
    bool CaptureInUse = false);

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
        if (i.NoticeActive) return new(NotchKind.Notice, i.TimerActive);
        if (i.HudActive) return new(NotchKind.Hud, i.TimerActive);
        if (i.MediaPlaying) return new(i.LyricLine ? NotchKind.Lyrics : NotchKind.Media, i.TimerActive);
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
        NotchKind.Timer => new(142, 34, 16),
        NotchKind.Hud => new(270, 40, 19),
        NotchKind.Alert => new(330, 60, 26),
        NotchKind.Expanded => new(600, 192, 32),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

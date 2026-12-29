namespace WinNotch.Core;

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool Contains(in PixelRect o) => Left <= o.Left && Top <= o.Top && Right >= o.Right && Bottom >= o.Bottom;
}

public enum Cover { None, Maximized, Fullscreen }

public static class WindowCover
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "#32769", "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        // Task view, Start, Alt+Tab and similar shell overlays cover the screen but are not apps.
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "Windows.UI.Core.CoreWindow",
    };

    /// <summary>
    /// Says how the foreground window covers the notch's monitor. A maximized window that still has its
    /// caption is never full screen, even when an auto-hidden taskbar lets it fill the monitor.
    /// </summary>
    public static Cover Classify(string className, in PixelRect window, in PixelRect monitor, bool maximized, bool hasCaption)
    {
        if (ShellClasses.Contains(className)) return Cover.None;
        if (window.Contains(monitor) && !(maximized && hasCaption)) return Cover.Fullscreen;
        var overlaps = window.Left < monitor.Right && window.Right > monitor.Left
                    && window.Top < monitor.Bottom && window.Bottom > monitor.Top;
        // A maximized window overhangs its neighbours by a few pixels, so require it to cover most of the width.
        var covered = Math.Min(window.Right, monitor.Right) - Math.Max(window.Left, monitor.Left);
        return maximized && overlaps && covered > monitor.Width / 2 ? Cover.Maximized : Cover.None;
    }
}

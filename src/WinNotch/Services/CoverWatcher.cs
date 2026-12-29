using System.Windows.Threading;
using WinNotch.Core;
using WinNotch.Interop;

namespace WinNotch.Services;

/// <summary>Reports whether the foreground window is maximized or full screen on the notch's display.</summary>
internal sealed class CoverWatcher : IDisposable
{
    private readonly Native.WinEventProc _proc;   // kept in a field so it is not garbage collected
    private readonly DispatcherTimer _settle;
    private readonly DispatcherTimer _fallback;
    private readonly IntPtr _foregroundHook;
    private IntPtr _moveHook;
    private uint _movePid;

    public string? Display { get; set; }
    public Cover Cover { get; private set; }
    public event Action? Changed;
    public event Action? ForegroundChanged;

    public CoverWatcher()
    {
        _proc = OnEvent;
        // Windows move through several sizes on the way to full screen; look once they stop.
        _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _settle.Tick += (_, _) => { _settle.Stop(); Check(); };
        // Events do the work. This slow check only catches a change that Windows did not announce.
        _fallback = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _fallback.Tick += (_, _) => Check();
        _fallback.Start();
        _foregroundHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
    }

    private void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (evt == Native.EVENT_SYSTEM_FOREGROUND) { ForegroundChanged?.Invoke(); Restart(); }
        // Object id 0 is the window itself; the rest are carets, cursors and controls.
        else if (idObject == 0 && hwnd == Native.GetForegroundWindow()) Restart();
    }

    private void Restart() { _settle.Stop(); _settle.Start(); }

    public void Check()
    {
        var hwnd = Native.GetForegroundWindow();
        var cover = Cover.None;
        if (hwnd != IntPtr.Zero)
        {
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            FollowMoves(pid);
            if (pid == Environment.ProcessId) return;   // our own windows do not change the answer
            if (Native.IsWindowVisible(hwnd) && Native.GetWindowRect(hwnd, out var r) && DisplayInfo.Find(Display) is { } d)
            {
                var caption = (Native.GetWindowLongPtrW(hwnd, Native.GWL_STYLE).ToInt64() & Native.WS_CAPTION) == Native.WS_CAPTION;
                cover = WindowCover.Classify(Native.ClassName(hwnd), r.ToPixelRect(), d.Monitor, Native.IsZoomed(hwnd), caption);
            }
        }
        if (cover == Cover) return;
        Cover = cover;
        Changed?.Invoke();
    }

    // Move events are frequent, so listen only to the program in front.
    private void FollowMoves(uint pid)
    {
        if (pid == _movePid) return;
        if (_moveHook != IntPtr.Zero) Native.UnhookWinEvent(_moveHook);
        _movePid = pid;
        _moveHook = pid == Environment.ProcessId ? IntPtr.Zero : Native.SetWinEventHook(
            Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _proc, pid, 0, Native.WINEVENT_OUTOFCONTEXT);
    }

    public void Dispose()
    {
        _settle.Stop();
        _fallback.Stop();
        Native.UnhookWinEvent(_foregroundHook);
        if (_moveHook != IntPtr.Zero) Native.UnhookWinEvent(_moveHook);
    }
}

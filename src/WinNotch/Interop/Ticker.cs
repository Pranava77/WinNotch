using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinNotch.Interop;

/// <summary>
/// Calls something every few milliseconds, on a thread of its own. The ordinary timers in Windows wake up only every
/// 16 milliseconds, which is as long as one picture on the screen, so scrolling with those would skip pictures.
/// </summary>
internal sealed class Ticker : IDisposable
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWaitableTimerExW(IntPtr security, string? name, uint flags, uint access);
    [DllImport("kernel32")] private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period, IntPtr done, IntPtr state, bool resume);
    [DllImport("kernel32")] private static extern bool CancelWaitableTimer(SafeWaitHandle timer);

    private sealed class Handle : WaitHandle { public Handle(IntPtr h) => SafeWaitHandle = new(h, ownsHandle: true); }

    private readonly Handle _timer;
    private readonly int _period;
    private volatile bool _disposed;

    public Ticker(int milliseconds, Action tick)
    {
        const uint highResolution = 2, allAccess = 0x1F0003;
        _period = milliseconds;
        var h = CreateWaitableTimerExW(IntPtr.Zero, null, highResolution, allAccess);
        if (h == IntPtr.Zero) h = CreateWaitableTimerExW(IntPtr.Zero, null, 0, allAccess);   // Windows before 2018
        if (h == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        _timer = new(h);
        new Thread(() => { while (_timer.WaitOne() && !_disposed) tick(); }) { IsBackground = true, Name = "Ticker", Priority = ThreadPriority.AboveNormal }.Start();
    }

    public void Start() => SetWaitableTimer(_timer.SafeWaitHandle, -_period * 10_000L, _period, IntPtr.Zero, IntPtr.Zero, false);
    public void Stop() => CancelWaitableTimer(_timer.SafeWaitHandle);

    /// <summary>The thread sees this at one last tick, and the handle goes with it.</summary>
    public void Dispose() { _disposed = true; Start(); }
}

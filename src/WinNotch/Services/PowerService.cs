using System.Runtime.InteropServices;
using WinNotch.Core;

namespace WinNotch.Services;

/// <summary>Turns Windows power messages into charger and low battery alerts. Nothing is polled.</summary>
internal sealed class PowerService : IDisposable
{
    private const int WM_POWERBROADCAST = 0x218, PowerStatusChange = 0xA, PowerSettingChange = 0x8013;
    private static readonly Guid Source = new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548"), Percentage = new("a7ad8041-b45a-4cae-87a3-eecbb468a9e1");

    [StructLayout(LayoutKind.Sequential)]
    private struct Status { public byte Line, Flag, Percent, Saver; public int LifeTime, FullLifeTime; }
    [DllImport("kernel32")] private static extern bool GetSystemPowerStatus(out Status status);
    [DllImport("user32")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr hwnd, in Guid setting, int flags);
    [DllImport("user32")] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    private readonly IntPtr[] _registrations;
    private PowerState? _state;

    public event Action<PowerAlert, int>? Alert;

    public PowerService(IntPtr hwnd)
    {
        _registrations = [RegisterPowerSettingNotification(hwnd, Source, 0), RegisterPowerSettingNotification(hwnd, Percentage, 0)];
        _state = Read();
    }

    public void OnMessage(int msg, IntPtr wParam)
    {
        if (msg != WM_POWERBROADCAST || (int)wParam is not (PowerStatusChange or PowerSettingChange) || Read() is not { } now) return;
        var alert = PowerAlerts.Between(_state, now);
        _state = now;
        if (alert != PowerAlert.None) Alert?.Invoke(alert, now.Percent ?? 0);
    }

    // Flag 128 means no battery; line and percent are 255 while unknown.
    private static PowerState? Read() => GetSystemPowerStatus(out var s) && s.Line <= 1
        ? new(s.Line == 1, (s.Flag & 128) != 0 || s.Percent > 100 ? null : s.Percent) : null;

    public void Dispose() { foreach (var r in _registrations) if (r != IntPtr.Zero) UnregisterPowerSettingNotification(r); }
}

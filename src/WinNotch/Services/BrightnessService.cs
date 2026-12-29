using System.Management;
using System.Threading.Channels;
using System.Windows.Threading;
using WinNotch.Interop;

namespace WinNotch.Services;

/// <summary>
/// Screen brightness. Built-in screens use WMI, which also reports the brightness keys. External monitors use
/// DDC/CI, which can take a tenth of a second per call, so all of this runs on one background worker.
/// </summary>
internal sealed class BrightnessService(Dispatcher ui, bool demo) : IDisposable
{
    private readonly Channel<double> _requests = Channel.CreateBounded<double>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
    private ManagementEventWatcher? _watcher;
    private bool _wmi;
    private string? _display;
    private DateTime _lastSet;

    public bool Available { get; private set; }
    public double Level { get; private set; }
    public event Action? Changed;
    public event Action? ChangedOutside;

    public void Start(string? display)
    {
        _display = display;
        if (demo) { Available = true; Level = 0.7; Changed?.Invoke(); return; }
        Task.Run(async () =>
        {
            Detect();
            await foreach (var level in _requests.Reader.ReadAllAsync()) Apply(level);
        });
    }

    /// <summary>Looks again after a monitor was plugged in or the notch moved to another display.</summary>
    public void Refresh(string? display)
    {
        _display = display;
        if (!demo) Task.Run(Detect);
    }

    public void SetLevel(double level)
    {
        if (!Available) return;
        Level = Math.Clamp(level, 0, 1);
        _lastSet = DateTime.UtcNow;
        _requests.Writer.TryWrite(Level);
        Changed?.Invoke();
    }

    private void Detect()
    {
        double? level = ReadWmi();
        _wmi = level is not null;
        if (_wmi) Watch(); else level = UseMonitor(ReadDdc);
        ui.BeginInvoke(() =>
        {
            Available = level is not null;
            Level = level ?? 0;
            Changed?.Invoke();
        });
    }

    private void Apply(double level)
    {
        if (_wmi) WriteWmi(level);
        else UseMonitor(h => ReadRange(h) is var (min, _, max) && Native.SetMonitorBrightness(h, (uint)Math.Round(min + (max - min) * level)) ? level : null);
    }

    private static double? ReadWmi()
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
            foreach (var o in search.Get()) using (o) return Convert.ToDouble(o["CurrentBrightness"]) / 100;
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException or UnauthorizedAccessException)
        { /* desktops without a built-in screen report "not supported" */ }
        catch (Exception e) { Log.Error("Reading the screen brightness", e); }
        return null;
    }

    private static void WriteWmi(double level)
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
            foreach (ManagementObject o in search.Get())
                using (o) o.InvokeMethod("WmiSetBrightness", [(uint)1, (byte)Math.Round(level * 100)]);
        }
        catch (Exception e) { Log.Error("Setting the screen brightness", e); }
    }

    private void Watch()
    {
        if (_watcher is not null) return;
        try
        {
            _watcher = new ManagementEventWatcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessEvent");
            _watcher.EventArrived += (_, e) =>
            {
                var level = Convert.ToDouble(e.NewEvent["Brightness"]) / 100;
                ui.BeginInvoke(() =>
                {
                    // Our own changes echo back here; they need no popup and must not fight the slider.
                    if (DateTime.UtcNow - _lastSet < TimeSpan.FromSeconds(1) || Math.Abs(level - Level) < 0.001) return;
                    Level = level;
                    Changed?.Invoke();
                    ChangedOutside?.Invoke();
                });
            };
            _watcher.Start();
        }
        catch (Exception e) { Log.Error("Watching the screen brightness", e); }
    }

    private static double? ReadDdc(IntPtr h) =>
        ReadRange(h) is var (min, current, max) ? (current - min) / (double)(max - min) : null;

    private static (uint Min, uint Current, uint Max)? ReadRange(IntPtr h) =>
        Native.GetMonitorBrightness(h, out var min, out var current, out var max) && max > min ? (min, current, max) : null;

    private double? UseMonitor(Func<IntPtr, double?> use)
    {
        try
        {
            if (DisplayInfo.Find(_display) is not { } d
                || !Native.GetNumberOfPhysicalMonitorsFromHMONITOR(d.Handle, out var n) || n == 0) return null;
            var monitors = new PHYSICAL_MONITOR[n];
            if (!Native.GetPhysicalMonitorsFromHMONITOR(d.Handle, n, monitors)) return null;
            try { return use(monitors[0].Handle); }
            finally { foreach (var m in monitors) Native.DestroyPhysicalMonitor(m.Handle); }
        }
        catch (Exception e) { Log.Error("Talking to the monitor", e); return null; }
    }

    public void Dispose()
    {
        _requests.Writer.TryComplete();
        try { _watcher?.Stop(); _watcher?.Dispose(); } catch (Exception e) { Log.Error("Closing brightness", e); }
    }
}

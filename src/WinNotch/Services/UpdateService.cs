using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace WinNotch.Services;

internal enum UpdateStatus { Off, UpToDate, Checking, Downloading, Ready, Failed }

/// <summary>
/// Looks for a new release, downloads it in the background, and installs it when nobody is using the PC.
/// The release address is set at build time with -p:UpdateRepo=https://github.com/owner/repo.
/// </summary>
internal sealed class UpdateService : IDisposable
{
    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(30), Every = TimeSpan.FromHours(4), Unused = TimeSpan.FromMinutes(10);

    private readonly UpdateManager? _manager;
    private readonly Func<bool> _automatic, _safeToRestart;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = FirstCheck };
    private readonly DispatcherTimer _install = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
    private UpdateInfo? _update;

    public UpdateStatus Status { get; private set; } = UpdateStatus.Off;
    public string? NewVersion => _update?.TargetFullRelease.Version.ToString();
    public event Action? Changed;
    /// <summary>The updater is waiting for this program to close so it can swap the files and start it again.</summary>
    public event Action? CloseRequested;

    public UpdateService(Func<bool> automatic, Func<bool> safeToRestart)
    {
        (_automatic, _safeToRestart) = (automatic, safeToRestart);
        try
        {
            if (Source() is { } source && new UpdateManager(source) is { IsInstalled: true } m) (_manager, Status) = (m, UpdateStatus.UpToDate);
        }
        catch (Exception e) { Log.Error("Setting up updates", e); }
        _timer.Tick += async (_, _) => { _timer.Interval = Every; if (_automatic()) await Check(); };
        _install.Tick += (_, _) => { if (_automatic() && _safeToRestart() && IdleTime() >= Unused) Install(); };
        if (_manager is not null) _timer.Start();
    }

    private static IUpdateSource? Source()
    {
        // The tests point this at a local folder.
        if (Environment.GetEnvironmentVariable("WINNOTCH_UPDATES") is { Length: > 0 } folder) return new SimpleFileSource(new(folder));
        var repo = typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateRepo")?.Value;
        return string.IsNullOrEmpty(repo) ? null : new GithubSource(repo, null, false);
    }

    public async Task Check()
    {
        if (_manager is null || Status is UpdateStatus.Checking or UpdateStatus.Downloading or UpdateStatus.Ready) return;
        try
        {
            Set(UpdateStatus.Checking);
            _update = await _manager.CheckForUpdatesAsync();
            if (_update is null) { Set(UpdateStatus.UpToDate); return; }
            Set(UpdateStatus.Downloading);
            await _manager.DownloadUpdatesAsync(_update);
            Set(UpdateStatus.Ready);
            _install.Start();
        }
        catch (Exception e)   // offline, rate limited, or a damaged download: try again at the next check
        {
            Log.Error("Checking for updates", e);
            _update = null;
            Set(UpdateStatus.Failed);
        }
    }

    public void Install()
    {
        if (_manager is null || Status != UpdateStatus.Ready || _update is null) return;
        try
        {
            _install.Stop();
            _manager.WaitExitThenApplyUpdates(_update.TargetFullRelease, silent: true, restart: true);
            CloseRequested?.Invoke();
        }
        catch (Exception e) { Log.Error("Installing the update", e); _update = null; Set(UpdateStatus.Failed); }
    }

    private void Set(UpdateStatus s) { Status = s; Changed?.Invoke(); }

    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public int Size; public uint Time; }
    [DllImport("user32")] private static extern bool GetLastInputInfo(ref LastInput info);

    private static TimeSpan IdleTime()
    {
        var info = new LastInput { Size = Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
    }

    public void Dispose() { _timer.Stop(); _install.Stop(); }
}

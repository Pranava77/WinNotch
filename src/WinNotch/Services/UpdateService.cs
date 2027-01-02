using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace WinNotch.Services;

internal enum UpdateStatus { Off, Idle, UpToDate, Checking, Downloading, Ready, Failed }

/// <summary>
/// Looks for a new release, downloads it in the background, and installs it when nobody is using the PC.
/// The release address is set at build time with -p:UpdateRepo=https://github.com/owner/repo.
/// </summary>
internal sealed class UpdateService : IDisposable
{
    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(30), Every = TimeSpan.FromHours(4), Unused = TimeSpan.FromMinutes(10);

    private readonly UpdateManager? _manager;
    private readonly bool _demo;
    private readonly Func<bool> _automatic, _safeToRestart;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = FirstCheck };
    private readonly DispatcherTimer _install = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
    private UpdateInfo? _update;

    public UpdateStatus Status { get; private set; } = UpdateStatus.Off;
    public string? NewVersion => _demo ? "9.9.9" : _update?.TargetFullRelease.Version.ToString();
    /// <summary>How much of the new version has arrived, from 0 to 1.</summary>
    public double Progress { get; private set; }
    /// <summary>When GitHub last gave an answer.</summary>
    public DateTime? LastChecked { get; private set; }
    /// <summary>What went wrong, when the status is Failed.</summary>
    public string Problem { get; private set; } = "";
    public event Action? Changed;
    /// <summary>The updater is waiting for this program to close so it can swap the files and start it again.</summary>
    public event Action? CloseRequested;

    public UpdateService(Func<bool> automatic, Func<bool> safeToRestart, bool demo)
    {
        (_automatic, _safeToRestart, _demo) = (automatic, safeToRestart, demo);
        if (demo) { Status = UpdateStatus.Idle; return; }
        try
        {
            if (Source() is { } source && new UpdateManager(source) is { IsInstalled: true } m) (_manager, Status) = (m, UpdateStatus.Idle);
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
        if (Status is UpdateStatus.Off or UpdateStatus.Checking or UpdateStatus.Downloading or UpdateStatus.Ready) return;
        if (_manager is null) { await Pretend(); return; }
        try
        {
            Set(UpdateStatus.Checking);
            _update = await _manager.CheckForUpdatesAsync();
            LastChecked = DateTime.Now;
            if (_update is null) { Set(UpdateStatus.UpToDate); return; }
            Progress = 0;
            Set(UpdateStatus.Downloading);
            // The downloader reports from its own threads.
            await _manager.DownloadUpdatesAsync(_update, percent => _timer.Dispatcher.BeginInvoke(() => Arrived(percent / 100.0)));
            Set(UpdateStatus.Ready);
            _install.Start();
        }
        catch (Exception e)   // offline, rate limited, or a damaged download: try again at the next check
        {
            Log.Error("Checking for updates", e);
            Problem = Status == UpdateStatus.Downloading ? "The download stopped. Check your connection and try again." : "GitHub did not answer. Check your connection and try again.";
            _update = null;
            Set(UpdateStatus.Failed);
        }
    }

    private void Arrived(double progress)
    {
        if (Status != UpdateStatus.Downloading || progress <= Progress) return;
        Progress = progress;
        Changed?.Invoke();
    }

    /// <summary>A made-up update for --demo, so the screens can be seen without a release.</summary>
    private async Task Pretend()
    {
        Set(UpdateStatus.Checking);
        await Task.Delay(700);
        LastChecked = DateTime.Now;
        Progress = 0;
        Set(UpdateStatus.Downloading);
        for (var i = 1; i <= 50; i++) { await Task.Delay(60); Arrived(i / 50.0); }
        Set(UpdateStatus.Ready);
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
        catch (Exception e) { Log.Error("Installing the update", e); _update = null; Problem = "The update could not be installed. Try again."; Set(UpdateStatus.Failed); }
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

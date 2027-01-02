using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using WinNotch.Core;

namespace WinNotch.Services;

/// <summary>Watches the Downloads folder for what browsers put there. It sleeps until something happens in that folder.</summary>
internal sealed class DownloadService : IDisposable
{
    private readonly Dispatcher _ui;
    private readonly string _folder;
    private readonly Settings _settings;
    private readonly DispatcherTimer _measure;
    private FileSystemWatcher? _watcher;

    public DownloadService(Dispatcher ui, Settings settings, string folder)
    {
        (_ui, _settings, _folder) = (ui, settings, folder);
        _measure = new(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Measure(), ui);
        _measure.Stop();
    }

    public Downloads All { get; } = new();
    /// <summary>Raised about twice a second during a download.</summary>
    public event Action? Progressed;

    public void Update()
    {
        if (_settings.DownloadAlerts == _watcher is not null) return;
        if (!_settings.DownloadAlerts) { Stop(); Progressed?.Invoke(); return; }
        try
        {
            _watcher = new(_folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size };
            void Do(Action what) => _ui.BeginInvoke(() => { if (_watcher is null) return; what(); if (All.Any) _measure.Start(); else { _measure.Stop(); Progressed?.Invoke(); } });
            _watcher.Created += (_, e) => { if (Downloads.IsPartial(e.FullPath)) Do(() => All.Touched(e.FullPath)); };
            _watcher.Changed += (_, e) => { if (Downloads.IsPartial(e.FullPath)) Do(() => All.Touched(e.FullPath)); };
            _watcher.Deleted += (_, e) => { if (Downloads.IsPartial(e.FullPath)) Do(() => All.Deleted(e.FullPath)); };
            _watcher.Renamed += (_, e) => { if (Downloads.IsPartial(e.OldFullPath) || Downloads.IsPartial(e.FullPath)) Do(() => All.Renamed(e.OldFullPath, e.FullPath, SizeOf)); };
            _watcher.Error += (_, e) => Log.Note($"Watching Downloads: {e.GetException().Message}");
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { Log.Note($"Watching Downloads: {e.Message}"); Stop(); }
    }

    private void Measure()
    {
        All.Measure(SizeOf);
        if (!All.Any) _measure.Stop();
        Progressed?.Invoke();
    }

    // The folder's own list of sizes is only updated when a file is closed, so ask the file.
    private static long? SizeOf(string path)
    {
        try { using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); return file.Length; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { return new FileInfo(path) is { Exists: true } f ? f.Length : null; }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Opens a file the way a double click does, so Windows still warns about unknown programs.</summary>
    public static void Open(string path) => Start(new ProcessStartInfo(path) { UseShellExecute = true });
    public static void ShowInFolder(string path) => Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));

    private static void Start(ProcessStartInfo what) => Task.Run(() =>
    {
        try { Process.Start(what)?.Dispose(); }
        catch (Exception e) { Log.Note($"Opening a download: {e.Message}"); }
    });

    private void Stop() { _measure.Stop(); _watcher?.Dispose(); _watcher = null; }

    public void Dispose() => Stop();
}

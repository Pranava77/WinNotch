using System.Windows;
using Velopack;
using WinNotch.Services;

namespace WinNotch;

public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _showSettings;
    private AppServices? _services;
    private NotchWindow? _notch;
    private SettingsWindow? _settings;
    private AddFavouriteWindow? _add;
    private static string? _updatedTo;

    [STAThread]
    private static void Main()
    {
        // Handles install, update and uninstall, then returns when this is a normal start.
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ => { Services.Startup.Enabled = false; Log.DeleteData(); })
            .OnRestarted(version => _updatedTo = version.ToString()).Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) => { Log.Error("Unexpected error", x.Exception); x.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Error("Fatal error", (Exception)x.ExceptionObject);

        // Starting it a second time opens Settings in the copy that is already running.
        _showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WinNotch.ShowSettings");
        _single = new Mutex(true, @"Local\WinNotch.Running", out var first);
        if (!first) { _showSettings.Set(); Shutdown(); return; }
        ThreadPool.RegisterWaitForSingleObject(_showSettings, (_, _) => Dispatcher.BeginInvoke(OpenSettings), null, -1, false);

        _services = new AppServices(Dispatcher, demo: e.Args.Contains("--demo"));
        _notch = new NotchWindow(_services);
        _notch.SettingsRequested += OpenSettings;
        _notch.UpdatesRequested += OpenUpdates;
        _notch.AddFavouriteRequested += AddFavourite;
        _notch.QuitRequested += _notch.Close;
        _notch.Closed += (_, _) => { _settings?.Close(); _add?.Close(); Shutdown(); };
        _notch.Show();
        _services.Updates.CloseRequested += _notch.Close;
        _services.Start();
        if (_updatedTo is not null) _notch.ShowUpdated(_updatedTo);
        if (e.Args.Contains("--settings")) OpenSettings();
    }

    private void OpenSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow(_services!);
            _settings.Applied += _notch!.ApplySettings;
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    private void OpenUpdates()
    {
        OpenSettings();
        _settings!.ShowUpdates();
    }

    private void AddFavourite()
    {
        if (_add is null)
        {
            _add = new AddFavouriteWindow(_services!.Favourites);
            _add.Closed += (_, _) => _add = null;
            _add.Show();
        }
        _add.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}

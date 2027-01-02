using System.IO;
using System.Windows.Threading;
using WinNotch.Core;
using WinNotch.Services;

namespace WinNotch;

/// <summary>Everything the windows share. Created once at startup.</summary>
internal sealed class AppServices : IDisposable
{
    private readonly JsonStore<Settings> _store = new(Path.Combine(Log.Folder, "settings.json"), e => Log.Error("Settings", e));

    public AppServices(Dispatcher ui, bool demo)
    {
        Settings = _store.Load();
        Media = demo ? new DemoMediaService() : new MediaService(ui);
        Volume = new(ui);
        Brightness = new(ui, demo);
        Capture = new(ui);
        Lyrics = new(Media, () => Settings.Lyrics, demo);
        Control = new(ui);
        Drop = new(ui, Awake, Control);
        Downloads = new(ui, Settings, Drop.Folder);
        Phone = new(ui, Awake, Drop.Folder);
        Notifications = new(ui, Settings);
        Focus = new(Timer, Settings.Focus, Settings.FocusMinutes);
        Microphone = new(ui, demo);
        Sound = new(demo);
        Weather = new(Settings, demo);
        Favourites = new(new(Path.Combine(Log.Folder, "favourites.json"), e => Log.Error("Favourites", e)));
        Updates = new(() => Settings.AutoUpdate, safeToRestart: () => !Timer.IsActive && !Awake.On && Drop.Current is null && Phone.Address is null && !Downloads.All.Any && !Control.Active, demo);
        Shelf = new(new(Path.Combine(Log.Folder, "shelf.json"), e => Log.Error("Shelf", e)));
    }

    public Settings Settings { get; }
    public IMediaService Media { get; }
    public VolumeService Volume { get; }
    public BrightnessService Brightness { get; }
    public CaptureService Capture { get; }
    public LyricsService Lyrics { get; }
    public UpdateService Updates { get; }
    public Shelf Shelf { get; }
    public DropService Drop { get; }
    public ControlService Control { get; }
    public DownloadService Downloads { get; }
    public PhoneService Phone { get; }
    public NotificationService Notifications { get; }
    public FocusTimer Focus { get; }
    public MicrophoneService Microphone { get; }
    public SoundService Sound { get; }
    public WeatherService Weather { get; }
    public Favourites Favourites { get; }
    public AwakeService Awake { get; } = new();
    public Countdown Timer { get; } = new();
    public ClipboardService Clipboard { get; } = new(new ClipboardHistory());

    public void Start()
    {
        Media.Start();
        Volume.Start();
        Microphone.Start();
        Capture.Start();
        Brightness.Start(Settings.Display);
        Drop.Start();
    }

    public void SaveSettings() => _store.Save(Settings);

    public void Dispose()
    {
        Updates.Dispose();
        Phone.Dispose();
        Downloads.Dispose();
        Notifications.Dispose();
        Drop.Dispose();
        Control.Dispose();
        Capture.Dispose();
        Volume.Dispose();
        Microphone.Dispose();
        Brightness.Dispose();
    }
}

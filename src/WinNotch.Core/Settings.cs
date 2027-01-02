using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinNotch.Core;

public enum NotchStyle { Notch, Island }

public sealed class Settings
{
    public NotchStyle Style { get; set; } = NotchStyle.Notch;
    public bool ExpandOnHover { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public bool ShowVisualizer { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;
    public bool ShrinkOverMaximized { get; set; } = true;
    public bool VolumePopup { get; set; } = true;
    public bool BrightnessPopup { get; set; } = true;
    public bool ClipboardHistory { get; set; } = true;
    public bool TimerSound { get; set; } = true;
    public bool Hotkey { get; set; } = true;
    public bool PowerAlerts { get; set; } = true;
    public bool HeadphoneAlerts { get; set; } = true;
    public bool CaptureDots { get; set; } = true;
    /// <summary>Off by default because it sends song titles to a website.</summary>
    public bool Lyrics { get; set; }
    /// <summary>Mute the microphone with Ctrl + Alt + Shift + M.</summary>
    public bool MicrophoneHotkey { get; set; } = true;
    /// <summary>Off by default because it sends the chosen city to a website.</summary>
    public bool Weather { get; set; }
    public WeatherPlace? WeatherPlace { get; set; }
    /// <summary>Null follows the region set in Windows.</summary>
    public bool? Fahrenheit { get; set; }
    /// <summary>One of <see cref="Core.Mascot.Characters"/>.</summary>
    public string Mascot { get; set; } = "fox";
    public bool MascotInPill { get; set; } = true;
    public bool MascotOnHome { get; set; } = true;
    /// <summary>The timer counts rounds of work and breaks.</summary>
    public bool Focus { get; set; }
    /// <summary>The length of a round of work in minutes, one of <see cref="FocusTimer.Plans"/>.</summary>
    public int FocusMinutes { get; set; } = 25;
    public bool DownloadAlerts { get; set; } = true;
    /// <summary>Off by default because it reads what other apps tell you.</summary>
    public bool Notifications { get; set; }
    /// <summary>Apps whose notifications stay out of the notch, by the name that Windows shows.</summary>
    public List<string> QuietApps { get; set; } = [];
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Windows device name such as \\.\DISPLAY2, or null for the main display.</summary>
    public string? Display { get; set; }
}

/// <summary>Reads and writes one JSON file. A missing or damaged file gives defaults instead of a crash.</summary>
public sealed class JsonStore<T>(string path, Action<Exception>? onError = null) where T : class, new()
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public T Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T() : new T();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            onError?.Invoke(e);
            return new T();
        }
    }

    public void Save(T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            onError?.Invoke(e);
        }
    }
}

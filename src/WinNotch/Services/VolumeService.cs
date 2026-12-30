using System.Runtime.InteropServices;
using System.Windows.Threading;
using WinNotch.Interop;

namespace WinNotch.Services;

/// <summary>Volume of the default output device. Windows reports changes, so nothing is polled.</summary>
internal sealed class VolumeService(Dispatcher ui) : IAudioEndpointVolumeCallback, IMMNotificationClient, IDisposable
{
    private static readonly Guid Ours = new("6d5f3b0e-0a6f-4e0e-9d5c-2f3f6a1c7b41");
    private IMMDeviceEnumerator? _devices;
    private IAudioEndpointVolume? _volume;

    public bool Available => _volume is not null;
    public double Level { get; private set; }
    public bool Muted { get; private set; }
    public event Action? Changed;
    /// <summary>The volume changed outside this app: a keyboard key, a headset, or another program.</summary>
    public event Action? ChangedOutside;
    /// <summary>Sound moved to headphones, with their name.</summary>
    public event Action<string>? HeadphonesConnected;

    public void Start()
    {
        try
        {
            _devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            _devices.RegisterEndpointNotificationCallback(this);
            Attach();
        }
        catch (Exception e) { Log.Error("Volume unavailable", e); }
    }

    private void Attach()
    {
        Detach();
        try
        {
            if (_devices is not null && _devices.GetDefaultAudioEndpoint(0, 1, out var device) >= 0 && device is not null
                && AudioDevices.Open<IAudioEndpointVolume>(device) is { } v)
            {
                _volume = v;
                v.RegisterControlChangeNotify(this);
                v.GetMasterVolumeLevelScalar(out var level);
                v.GetMute(out var muted);
                (Level, Muted) = (level, muted);
            }
        }
        catch (Exception e) { Log.Error("Opening the audio device", e); }
        Changed?.Invoke();
    }

    private void AnnounceHeadphones()
    {
        try
        {
            if (_devices is null || _devices.GetDefaultAudioEndpoint(0, 1, out var device) < 0 || device is null) return;
            var (name, full, headphones) = AudioDevices.Describe(device);
            if (headphones) HeadphonesConnected?.Invoke(name ?? full ?? "Headphones");
        }
        catch (Exception e) { Log.Error("Reading the audio device name", e); }
    }

    private void Detach()
    {
        if (_volume is null) return;
        try { _volume.UnregisterControlChangeNotify(this); } catch (Exception e) { Log.Error("Closing the audio device", e); }
        _volume = null;
    }

    public void SetLevel(double level)
    {
        if (_volume is null) return;
        level = Math.Clamp(level, 0, 1);
        if (_volume.SetMasterVolumeLevelScalar((float)level, Ours) >= 0) Level = level;
        if (Muted && Level > 0) { Muted = false; _volume.SetMute(false, Ours); }
        Changed?.Invoke();
    }

    public void ToggleMute()
    {
        if (_volume is null) return;
        if (_volume.SetMute(!Muted, Ours) >= 0) Muted = !Muted;
        Changed?.Invoke();
    }

    // Called by Windows on its own threads.
    int IAudioEndpointVolumeCallback.OnNotify(IntPtr data)
    {
        var n = Marshal.PtrToStructure<VolumeNotification>(data);
        if (n.Context == Ours) return 0;
        ui.BeginInvoke(() =>
        {
            var muted = n.Muted != 0;
            var real = Math.Abs(Level - n.Volume) > 0.001 || Muted != muted;
            (Level, Muted) = (n.Volume, muted);
            Changed?.Invoke();
            if (real) ChangedOutside?.Invoke();
        });
        return 0;
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? id)
    {
        if (flow == 0 && role == 1) ui.BeginInvoke(() => { Attach(); AnnounceHeadphones(); });
    }
    void IMMNotificationClient.OnDeviceStateChanged(string id, int state) { }
    void IMMNotificationClient.OnDeviceAdded(string id) { }
    void IMMNotificationClient.OnDeviceRemoved(string id) { }
    void IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) { }

    public void Dispose()
    {
        Detach();
        try { _devices?.UnregisterEndpointNotificationCallback(this); } catch (Exception e) { Log.Error("Closing audio", e); }
    }
}

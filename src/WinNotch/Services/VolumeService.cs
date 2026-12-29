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
                && device.Activate(typeof(IAudioEndpointVolume).GUID, 23, IntPtr.Zero, out var o) >= 0 && o is IAudioEndpointVolume v)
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
            if (_devices is null || _devices.GetDefaultAudioEndpoint(0, 1, out var device) < 0 || device is null
                || device.OpenPropertyStore(0, out var store) < 0 || store is null) return;
            // Form factors 3 and 5 are headphones and headset.
            if (Read(store, new("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0, v => v.Number) is not (3 or 5)) return;
            var name = Read(store, new("026e516e-b814-414b-83cd-856d6fef4822"), 2, v => v.Text)
                    ?? Read(store, new("a45c254e-df1c-4efd-8020-67d146a850e0"), 14, v => v.Text);
            HeadphonesConnected?.Invoke(name ?? "Headphones");
        }
        catch (Exception e) { Log.Error("Reading the audio device name", e); }

        static T? Read<T>(IPropertyStore store, Guid format, int id, Func<PropVariant, T?> get)
        {
            if (store.GetValue(new PropertyKey { Format = format, Id = id }, out var v) < 0) return default;
            try { return get(v); } finally { v.Clear(); }
        }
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

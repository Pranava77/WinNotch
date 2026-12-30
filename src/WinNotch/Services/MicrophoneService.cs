using System.Runtime.InteropServices;
using System.Windows.Threading;
using WinNotch.Interop;

namespace WinNotch.Services;

/// <summary>
/// One switch for every microphone, so it works in any app. It uses the mute that Windows itself has, and Windows
/// reports changes made elsewhere, so nothing is polled.
/// </summary>
internal sealed class MicrophoneService(Dispatcher ui, bool demo) : IAudioEndpointVolumeCallback, IMMNotificationClient, IDisposable
{
    private static readonly Guid Ours = new("0f0c3a57-6c1f-4b53-8f6e-3c1f7f0f8f11");
    private readonly List<IAudioEndpointVolume> _microphones = [];
    private IMMDeviceEnumerator? _devices;
    private bool _looking;

    public bool Available { get; private set; }
    /// <summary>Every microphone is muted.</summary>
    public bool Muted { get; private set; }
    public event Action? Changed;
    /// <summary>The microphones were muted or unmuted, here or in Windows.</summary>
    public event Action? Switched;

    public void Start()
    {
        if (demo) { Available = true; Changed?.Invoke(); return; }
        try
        {
            _devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            _devices.RegisterEndpointNotificationCallback(this);
        }
        catch (Exception e) { Log.Error("Microphones unavailable", e); }
        Attach();
        Muted = AllMuted();   // quietly: this is how it was before the app started
        Changed?.Invoke();
    }

    private void Attach()
    {
        Detach();
        try
        {
            if (_devices is not null)
                foreach (var device in AudioDevices.Active(_devices, AudioDevices.Recording))
                    if (AudioDevices.Open<IAudioEndpointVolume>(device) is { } v) { _microphones.Add(v); v.RegisterControlChangeNotify(this); }
        }
        catch (Exception e) { Log.Error("Opening the microphones", e); }
        Available = _microphones.Count > 0;
    }

    private void Detach()
    {
        foreach (var m in _microphones)
            try { m.UnregisterControlChangeNotify(this); } catch (Exception e) { Log.Error("Closing a microphone", e); }
        _microphones.Clear();
    }

    private bool AllMuted() => _microphones.Count > 0 && _microphones.TrueForAll(m => m.GetMute(out var muted) >= 0 && muted);

    public void Toggle()
    {
        if (!Available) return;
        var mute = !Muted;
        if (!demo) MuteAll(mute);
        Show(demo ? mute : AllMuted());
    }

    private void MuteAll(bool mute) { foreach (var m in _microphones) m.SetMute(mute, Ours); }

    private void Show(bool muted)
    {
        var switched = muted != Muted;
        Muted = muted;
        Changed?.Invoke();
        if (switched) Switched?.Invoke();
    }

    // Called by Windows on its own threads.
    int IAudioEndpointVolumeCallback.OnNotify(IntPtr data)
    {
        if (Marshal.PtrToStructure<VolumeNotification>(data).Context != Ours) ui.BeginInvoke(() => { if (_microphones.Count > 0) Show(AllMuted()); });
        return 0;
    }

    // Plugging something in causes several of these at once.
    private void LookAgain() => ui.BeginInvoke(() =>
    {
        if (_looking) return;
        _looking = true;
        ui.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _looking = false;
            Attach();
            // Someone who muted themselves expects a microphone plugged in afterwards to be muted too.
            if (Muted) MuteAll(true);
            Show(_microphones.Count > 0 ? AllMuted() : Muted);
        });
    });

    void IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? id) { }
    void IMMNotificationClient.OnDeviceStateChanged(string id, int state) => LookAgain();
    void IMMNotificationClient.OnDeviceAdded(string id) => LookAgain();
    void IMMNotificationClient.OnDeviceRemoved(string id) => LookAgain();
    void IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) { }

    public void Dispose()
    {
        Detach();
        try { _devices?.UnregisterEndpointNotificationCallback(this); } catch (Exception e) { Log.Error("Closing the microphones", e); }
    }
}

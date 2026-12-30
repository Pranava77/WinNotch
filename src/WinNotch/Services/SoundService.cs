using System.Diagnostics;
using System.IO;
using WinNotch.Interop;

namespace WinNotch.Services;

internal sealed record SoundOutput(string Id, string Name, bool Headphones, bool Current);

/// <summary>One app that has sound open. A browser can have several streams, and they move together.</summary>
internal sealed class SoundApp(string key, string name, string? program)
{
    public string Key => key;
    public string Name => name;
    /// <summary>Its program file, or null for Windows' own sounds.</summary>
    public string? Program => program;
    public double Level { get; set; }
    public bool Muted { get; set; }
    public List<ISimpleAudioVolume> Streams { get; } = [];
}

/// <summary>Volume for each app, and which device plays the sound. It is read only while its page is open.</summary>
internal sealed class SoundService(bool demo)
{
    private static readonly Guid Ours = new("3b7c0c0e-6a55-4a5e-8f43-0d1b1c9b2f60");
    private IMMDeviceEnumerator? _devices;

    public IReadOnlyList<SoundOutput> Outputs { get; private set; } = [];
    public IReadOnlyList<SoundApp> Apps { get; private set; } = [];

    public void Read()
    {
        if (demo) { if (Apps.Count == 0) ShowDemo(); return; }
        try
        {
            _devices ??= (IMMDeviceEnumerator)new MMDeviceEnumerator();
            string? current = null;
            if (_devices.GetDefaultAudioEndpoint(AudioDevices.Playback, 1, out var device) >= 0 && device is not null) device.GetId(out current);
            Outputs = AudioDevices.Active(_devices, AudioDevices.Playback).Select(d =>
            {
                d.GetId(out var id);
                var (name, full, headphones) = AudioDevices.Describe(d);
                return new SoundOutput(id, full ?? name ?? "Speakers", headphones, id == current);
            }).ToList();
            Apps = device is null ? [] : ReadApps(device);
        }
        catch (Exception e) { Log.Error("Reading the sound devices", e); (Outputs, Apps) = ([], []); }
    }

    private static List<SoundApp> ReadApps(IMMDevice device)
    {
        var apps = new Dictionary<string, SoundApp>(StringComparer.OrdinalIgnoreCase);
        // A new manager each time, because an old one does not list apps that started later.
        if (AudioDevices.Open<IAudioSessionManager2>(device) is not { } manager || manager.GetSessionEnumerator(out var sessions) < 0
            || sessions is null || sessions.GetCount(out var count) < 0) return [];
        for (var i = 0; i < count; i++)
        {
            if (sessions.GetSession(i, out var session) < 0 || session is not IAudioSessionControl2 control || session is not ISimpleAudioVolume volume
                || control.GetState(out var state) < 0 || state == 2) continue;
            var system = control.IsSystemSoundsSession() == 0;
            control.GetProcessId(out var pid);
            var program = system ? null : Native.ProgramOf(pid);
            var name = system ? "System sounds" : program is not null ? Path.GetFileNameWithoutExtension(program) : NameOf(pid);
            if (name is null) continue;   // it has just closed
            var key = program ?? name;
            volume.GetMasterVolume(out var level);
            volume.GetMute(out var muted);
            if (!apps.TryGetValue(key, out var app)) apps[key] = app = new(key, name, program) { Muted = true };
            app.Level = Math.Max(app.Level, level);
            app.Muted &= muted;
            app.Streams.Add(volume);
        }
        // By name, so that rows stay where they are while sounds start and stop.
        return apps.Values.OrderBy(a => a.Program is null).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string? NameOf(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    public void SetLevel(SoundApp app, double level)
    {
        app.Level = Math.Clamp(level, 0, 1);
        foreach (var s in app.Streams) s.SetMasterVolume((float)app.Level, Ours);
        if (app.Muted && app.Level > 0) ToggleMute(app);
    }

    public void ToggleMute(SoundApp app)
    {
        app.Muted = !app.Muted;
        foreach (var s in app.Streams) s.SetMute(app.Muted, Ours);
    }

    /// <summary>Plays everything through this device from now on, calls included.</summary>
    public void Use(SoundOutput output)
    {
        if (!demo)
            try
            {
                var policy = (IPolicyConfig)new PolicyConfigClient();
                foreach (var role in (int[])[0, 1, 2])   // system sounds, music, and calls
                    if (policy.SetDefaultEndpoint(output.Id, role) is < 0 and var problem) Log.Note($"Switching the sound to another device gave 0x{problem:X8}");
            }
            catch (Exception e) { Log.Error("Switching the sound to another device", e); }
        else Outputs = Outputs.Select(o => o with { Current = o.Id == output.Id }).ToList();
        Read();
    }

    private void ShowDemo()
    {
        Outputs = [new("1", "Speakers (Realtek Audio)", false, true), new("2", "Headphones (WH-1000XM4)", true, false)];
        Apps = [new("a", "Google Chrome", null) { Level = 0.8 }, new("b", "Microsoft Teams", null) { Level = 1 },
            new("c", "Spotify", null) { Level = 0.45 }, new("d", "System sounds", null) { Level = 0.3 }];
    }
}

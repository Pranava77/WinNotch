using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinNotch.Core;

namespace WinNotch.Services;

/// <summary>
/// Which apps are using the microphone and camera, from the same record that Windows' own privacy page shows.
/// It sleeps until Windows changes that record.
/// </summary>
internal sealed class CaptureService(Dispatcher ui) : IDisposable
{
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    [DllImport("advapi32")] private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool subtree, int filter, SafeWaitHandle handle, bool async);

    private readonly ManualResetEvent _stop = new(false);

    public IReadOnlyList<string> Microphone { get; private set; } = [];
    public IReadOnlyList<string> Camera { get; private set; } = [];
    public bool InUse => Microphone.Count + Camera.Count > 0;
    public event Action? Changed;

    public void Start() => new Thread(Watch) { IsBackground = true, Name = "Microphone and camera" }.Start();

    private void Watch()
    {
        try
        {
            using var mic = Registry.CurrentUser.OpenSubKey(Store + "microphone");
            using var cam = Registry.CurrentUser.OpenSubKey(Store + "webcam");
            using var changed = new AutoResetEvent(false);
            WaitHandle[] handles = [_stop, changed];
            do
            {
                // Listen before reading, so that a change in between is not missed. 1 is subkeys, 4 is values.
                foreach (var key in new[] { mic, cam })
                    if (key is not null) RegNotifyChangeKeyValue(key.Handle, true, 1 | 4, changed.SafeWaitHandle, true);
                var (m, c) = (Users(mic), Users(cam));
                ui.BeginInvoke(() =>
                {
                    if (Microphone.SequenceEqual(m) && Camera.SequenceEqual(c)) return;
                    (Microphone, Camera) = (m, c);
                    Changed?.Invoke();
                });
            } while (WaitHandle.WaitAny(handles) != 0);
        }
        catch (Exception e) { Log.Error("Watching the microphone and camera", e); }
    }

    private static List<string> Users(RegistryKey? root)
    {
        var names = new List<string>();
        if (root is null) return names;
        Collect(root, desktop: false);
        using var other = root.OpenSubKey("NonPackaged");
        if (other is not null) Collect(other, desktop: true);
        return names;

        void Collect(RegistryKey parent, bool desktop)
        {
            foreach (var name in parent.GetSubKeyNames())
            {
                if (name == "NonPackaged") continue;
                using var app = parent.OpenSubKey(name);
                if (!CaptureUse.InUse(app?.GetValue("LastUsedTimeStart") as long?, app?.GetValue("LastUsedTimeStop") as long?)) continue;
                var label = CaptureUse.AppName(name);
                // A program that crashed never gets its stop time written, so check that it is still running.
                if (!desktop || Running(label)) names.Add(label);
            }
        }
    }

    private static bool Running(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    public void Dispose() => _stop.Set();
}

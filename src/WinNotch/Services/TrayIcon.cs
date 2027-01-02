using System.Runtime.InteropServices;
using WinNotch.Interop;

namespace WinNotch.Services;

internal sealed class TrayIcon : IDisposable
{
    public const int Message = Native.WM_APP + 1;
    private static readonly uint TaskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
    private readonly IntPtr _hwnd;
    private readonly IntPtr _icon;

    /// <summary>Set when an update is waiting, to offer it in the menu.</summary>
    public string? UpdateVersion { get; set; }
    public event Action? Update, CheckForUpdates;
    public event Action? Open, Settings, Quit;

    public TrayIcon(IntPtr hwnd)
    {
        _hwnd = hwnd;
        var small = new IntPtr[1];
        Native.ExtractIconExW(Environment.ProcessPath!, 0, null, small, 1);
        _icon = small[0];
        Notify(0);
    }

    private void Notify(uint action)
    {
        var data = new NOTIFYICONDATA
        {
            Size = Marshal.SizeOf<NOTIFYICONDATA>(), Hwnd = _hwnd, Id = 1, Flags = 1 | 2 | 4,
            CallbackMessage = Message, Icon = _icon, Tip = "WinNotch", Info = "", InfoTitle = "",
        };
        Native.Shell_NotifyIconW(action, ref data);
    }

    public void OnMessage(int msg, IntPtr lParam)
    {
        if (msg == TaskbarCreated) Notify(0);   // Explorer restarted and forgot every icon
        else if (msg == Message)
        {
            switch ((int)lParam & 0xFFFF)
            {
                case Native.WM_LBUTTONUP: Open?.Invoke(); break;
                case Native.WM_RBUTTONUP: ShowMenu(); break;
            }
        }
    }

    private void ShowMenu()
    {
        var menu = Native.CreatePopupMenu();
        Native.AppendMenuW(menu, 0, 1, "Open notch");
        Native.AppendMenuW(menu, 0, 2, "Settings…");
        if (UpdateVersion is not null) Native.AppendMenuW(menu, 0, 4, $"Restart and update to {UpdateVersion}");
        else Native.AppendMenuW(menu, 0, 5, "Check for updates…");
        Native.AppendMenuW(menu, 0x800, 0, null);
        Native.AppendMenuW(menu, 0, 3, "Quit WinNotch");
        Native.GetCursorPos(out var p);
        Native.SetForegroundWindow(_hwnd);   // without this the menu stays open when you click elsewhere
        var choice = Native.TrackPopupMenu(menu, 0x100 | 0x20, p.X, p.Y, 0, _hwnd, IntPtr.Zero);
        Native.DestroyMenu(menu);
        (choice switch { 1 => Open, 2 => Settings, 3 => Quit, 4 => Update, 5 => CheckForUpdates, _ => null })?.Invoke();
    }

    public void Dispose()
    {
        Notify(2);
        Native.DestroyIcon(_icon);
    }
}

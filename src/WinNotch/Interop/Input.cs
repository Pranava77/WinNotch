using System.Runtime.InteropServices;
using WinNotch.Core.Drop;

namespace WinNotch.Interop;

/// <summary>Plays mouse and keyboard input, and hears about input from the PC's own mouse and keyboard.</summary>
internal static class Input
{
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] private struct Union { [FieldOffset(0)] public MOUSEINPUT Mouse; [FieldOffset(0)] public KEYBDINPUT Key; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint Type; public Union U; }
    [StructLayout(LayoutKind.Sequential)] private struct MSLLHOOKSTRUCT { public POINT Point; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public uint Vk, Scan, Flags, Time; public IntPtr Extra; }
    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32")] private static extern uint SendInput(uint count, in INPUT input, int size);
    [DllImport("user32")] private static extern IntPtr WindowFromPoint(POINT at);
    [DllImport("user32")] private static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32")] private static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);

    // Each gives false when Windows refuses, as it does while it shows the lock screen or asks for an administrator.

    private static bool Mouse(uint flags, int data = 0, int x = 0, int y = 0) =>
        SendInput(1, new INPUT { Type = 0, U = new() { Mouse = new() { X = x, Y = y, Data = (uint)data, Flags = flags } } }, Marshal.SizeOf<INPUT>()) == 1;

    public static bool MoveTo(int x, int y)
    {
        const uint move = 1, absolute = 0x8000, virtualDesk = 0x4000;
        // Windows turns 0 to 65535 back into pixels by rounding down, so round up here to land on the same pixel.
        static int Place(int at, int start, int size) => (int)Math.Ceiling((at - start) * 65536.0 / Math.Max(1, size));
        return Mouse(move | absolute | virtualDesk, 0, Place(x, GetSystemMetrics(76), GetSystemMetrics(78)), Place(y, GetSystemMetrics(77), GetSystemMetrics(79)));
    }

    public static bool Button(int button, bool down)
    {
        // For someone who swapped the buttons in Windows, the main one is still the main one.
        if (button < 2 && GetSystemMetrics(23) != 0) button = 1 - button;
        return button switch
        {
            0 => Mouse(down ? 2u : 4u), 1 => Mouse(down ? 8u : 0x10u), 2 => Mouse(down ? 0x20u : 0x40u),
            _ => Mouse(down ? 0x80u : 0x100u, button == 3 ? 1 : 2),
        };
    }

    /// <summary>Several steps go out one by one, because some programs count messages instead of reading the amount.</summary>
    public static bool Scroll(int right, int up, bool exact)
    {
        if (exact) return (up == 0 || Mouse(0x800, up)) && (right == 0 || Mouse(0x1000, right));
        for (var i = Math.Abs(up) / ControlWheel.Step; i > 0; i--) if (!Mouse(0x800, Math.Sign(up) * ControlWheel.Step)) return false;
        for (var i = Math.Abs(right) / ControlWheel.Step; i > 0; i--) if (!Mouse(0x1000, Math.Sign(right) * ControlWheel.Step)) return false;
        return true;
    }

    /// <summary>
    /// The program under the pointer scrolls by exact amounts, so small ones make it smooth. Laptop touchpads send those to
    /// every program. Only programs made with WPF, such as Visual Studio, take each of them as a full step of a wheel.
    /// </summary>
    public static bool ScrollsExactly() =>
        !Native.GetCursorPos(out var at) || !Native.ClassName(GetAncestor(WindowFromPoint(at), 2)).StartsWith("HwndWrapper[", StringComparison.Ordinal);

    /// <summary>At that place is another window, or another part of one, than under the pointer now.</summary>
    public static bool LeavesWindow(int x, int y) => !Native.GetCursorPos(out var at) || WindowFromPoint(at) != WindowFromPoint(new() { X = x, Y = y });

    public static bool Key(int scan, bool down)
    {
        const uint extended = 1, up = 2, byScan = 8;
        // The number pad by scan code gives arrows while Num Lock is off. A Mac has no Num Lock, so ask for the digits.
        ushort vk = scan switch
        {
            0x47 or 0x48 or 0x49 => (ushort)(0x67 + scan - 0x47), 0x4B or 0x4C or 0x4D => (ushort)(0x64 + scan - 0x4B),
            0x4F or 0x50 or 0x51 => (ushort)(0x61 + scan - 0x4F), 0x52 => 0x60, 0x53 => 0x6E, _ => 0,
        };
        var flags = (vk == 0 ? byScan : 0) | (scan >= 0xE000 ? extended : 0) | (down ? 0 : up);
        return SendInput(1, new INPUT { Type = 1, U = new() { Key = new() { Vk = vk, Scan = (ushort)(scan & 0xFF), Flags = flags } } }, Marshal.SizeOf<INPUT>()) == 1;
    }

    /// <summary>
    /// Reports the PC's own mouse and keyboard while it exists. Programs that play input, WinNotch included, are left out.
    /// Create and dispose it on one thread that handles window messages. It only looks: nothing is stored or held back.
    /// </summary>
    public sealed class Watch : IDisposable
    {
        private readonly HookProc _onMouse, _onKey;   // kept here so that they are not collected
        private readonly IntPtr _mouse, _key;

        public Watch(Action<int, int> moved, Action used)
        {
            _onMouse = (code, message, data) =>
            {
                if (code == 0 && Marshal.PtrToStructure<MSLLHOOKSTRUCT>(data) is var m && (m.Flags & 3) == 0)
                    if (message == 0x200) moved(m.Point.X, m.Point.Y); else used();
                return CallNextHookEx(IntPtr.Zero, code, message, data);
            };
            _onKey = (code, message, data) =>
            {
                if (code == 0 && (Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data).Flags & 0x92) == 0) used();   // pressed, not released, by a real key
                return CallNextHookEx(IntPtr.Zero, code, message, data);
            };
            var module = GetModuleHandleW(null);
            _mouse = SetWindowsHookExW(14, _onMouse, module, 0);
            _key = SetWindowsHookExW(13, _onKey, module, 0);
        }

        public bool Works => _mouse != IntPtr.Zero && _key != IntPtr.Zero;

        public void Dispose()
        {
            if (_mouse != IntPtr.Zero) UnhookWindowsHookEx(_mouse);
            if (_key != IntPtr.Zero) UnhookWindowsHookEx(_key);
        }
    }
}

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using WinNotch.Interop;

namespace WinNotch.Services;

internal static class FileIcons
{
    /// <summary>
    /// The icon for a file type. It asks by name only and never opens the file, so offline network drives,
    /// cloud files and sleeping USB drives cannot freeze the notch.
    /// </summary>
    public static BitmapSource? For(string path, bool folder)
    {
        const uint useAttributes = 0x10, icon = 0x100;
        var info = new SHFILEINFO();
        Native.SHGetFileInfoW(path, folder ? 0x10u : 0x80u, ref info, Marshal.SizeOf<SHFILEINFO>(), icon | useAttributes);
        if (info.Icon == IntPtr.Zero) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { Native.DestroyIcon(info.Icon); }
    }
}

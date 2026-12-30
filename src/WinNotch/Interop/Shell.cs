using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinNotch.Core;

namespace WinNotch.Interop;

[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    [PreserveSig] int BindToHandler(IntPtr context, in Guid handler, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? result);
    [PreserveSig] int GetParent(out IntPtr parent);
    [PreserveSig] int GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
}

[ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumShellItems
{
    [PreserveSig] int Next(int count, out IShellItem? item, out int fetched);
}

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE { public int Width, Height; }

[ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemImageFactory
{
    [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
}

/// <summary>Installed apps and their icons. These calls read the disk, so keep them off the UI thread.</summary>
internal static class Shell
{
    public const string AppsFolder = @"shell:AppsFolder\";

    /// <summary>Everything in the Start menu's list of apps, including apps from the Microsoft Store.</summary>
    public static List<Favourite> InstalledApps()
    {
        var apps = new List<Favourite>();
        if (Native.SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, typeof(IShellItem).GUID, out var o) < 0 || o is not IShellItem folder
            || folder.BindToHandler(IntPtr.Zero, new("94F60519-2850-4924-AA5A-D15E84868039"), typeof(IEnumShellItems).GUID, out var e) < 0 || e is not IEnumShellItems items) return apps;
        while (items.Next(1, out var item, out _) == 0 && item is not null)
        {
            // The name people see, and the id that opens it.
            if (item.GetDisplayName(0, out var name) >= 0 && item.GetDisplayName(0x80018001, out var id) >= 0 && !string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id))
                apps.Add(new(name, AppsFolder + id));
        }
        return apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The real icon of a program, file, folder or installed app, with its see-through parts.</summary>
    public static ImageSource? Icon(string target, int pixels)
    {
        const int iconOnly = 4;
        if (Native.SHCreateItemFromParsingName(target, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var o) < 0 || o is not IShellItemImageFactory factory
            || factory.GetImage(new() { Width = pixels, Height = pixels }, iconOnly, out var bitmap) < 0) return null;
        var screen = Native.GetDC(IntPtr.Zero);
        try
        {
            var info = new BITMAPINFOHEADER { Size = Marshal.SizeOf<BITMAPINFOHEADER>() };
            if (Native.GetDIBits(screen, bitmap, 0, 0, null, ref info, 0) == 0) return null;   // asks for the size
            var (width, height) = (info.Width, Math.Abs(info.Height));
            // A negative height gives the top row first.
            info = new() { Size = info.Size, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            var bits = new byte[width * height * 4];
            if (Native.GetDIBits(screen, bitmap, 0, (uint)height, bits, ref info, 0) == 0) return null;
            // Old icons have no transparency at all, which would make every pixel invisible.
            var visible = false;
            for (var i = 3; i < bits.Length && !visible; i += 4) visible = bits[i] != 0;
            if (!visible) for (var i = 3; i < bits.Length; i += 4) bits[i] = 255;
            var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, bits, width * 4);
            image.Freeze();
            return image;
        }
        finally { Native.ReleaseDC(IntPtr.Zero, screen); Native.DeleteObject(bitmap); }
    }
}

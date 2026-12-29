namespace WinNotch.Core;

public static class CaptureUse
{
    /// <summary>Windows keeps a start and stop time for each app; the stop time is zero while the device is in use.</summary>
    public static bool InUse(long? started, long? stopped) => started > 0 && stopped == 0;

    /// <summary>Turns a registry key name into a program name: C:#Apps#Zoom.exe, or a Store package such as Microsoft.WindowsCamera_8wekyb3d8bbwe.</summary>
    public static string AppName(string key)
    {
        if (key.Contains('#'))
        {
            var file = key[(key.LastIndexOf('#') + 1)..];
            return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
        }
        var package = key.Split('_')[0];
        return package[(package.LastIndexOf('.') + 1)..];
    }
}

using System.Diagnostics;
using System.Windows.Media;
using WinNotch.Interop;

namespace WinNotch.Services;

/// <summary>Names and icons of programs, read once each and away from the UI thread.</summary>
internal static class AppLook
{
    private static readonly Dictionary<string, Task<ImageSource?>> Icons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<string?>> Names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Call from the UI thread. Null when it has no icon, or is gone.</summary>
    public static Task<ImageSource?> Icon(string target) => Once(Icons, target, () => Shell.Icon(target, 64));

    /// <summary>What the program calls itself, such as "Google Chrome" for chrome.exe.</summary>
    public static Task<string?> Name(string program) => Once(Names, program, () => FileVersionInfo.GetVersionInfo(program).FileDescription?.Trim());

    private static Task<T?> Once<T>(Dictionary<string, Task<T?>> known, string key, Func<T?> read) where T : class
    {
        if (known.TryGetValue(key, out var task)) return task;
        return known[key] = Task.Run(() =>
        {
            try { return read(); }
            catch (Exception e) { Log.Error("Reading an app's name or icon", e); return null; }
        });
    }
}

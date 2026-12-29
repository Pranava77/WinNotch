using System.IO;

namespace WinNotch.Services;

internal static class Log
{
    /// <summary>%LocalAppData%\WinNotch, or WINNOTCH_DATA when set, which the tests use.</summary>
    public static readonly string Folder = Environment.GetEnvironmentVariable("WINNOTCH_DATA") is { Length: > 0 } dir
        ? dir
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinNotch");

    /// <summary>Removes the settings, shelf list and log. Used when the app is uninstalled.</summary>
    public static void DeleteData()
    {
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* leftovers are harmless */ }
    }

    private static readonly Lock Gate = new();

    public static void Error(string where, Exception e) => Note($"{where}: {e}");

    public static void Note(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var file = Path.Combine(Folder, "log.txt");
                if (File.Exists(file) && new FileInfo(file).Length > 512 * 1024) File.Delete(file);
                File.AppendAllText(file, $"{DateTime.Now:s} {text}{Environment.NewLine}");
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* nowhere left to report to */ }
    }
}

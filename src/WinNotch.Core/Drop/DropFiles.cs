using System.Text;

namespace WinNotch.Core.Drop;

/// <summary>Which files to send, and where received ones may go.</summary>
public static class DropFiles
{
    public const int MaxFiles = 20_000;
    private const string Staging = ".winnotch-";
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Lists the files to send, looking inside folders. Links are skipped, because they can lead anywhere, even in circles.</summary>
    public static List<(string Source, DropFile File)> List(IEnumerable<string> paths)
    {
        var all = new List<(string, DropFile)>();
        void Add(FileSystemInfo item, string name)
        {
            if (item is FileInfo file) all.Add((file.FullName, new(name.Normalize(NormalizationForm.FormC), file.Length)));
            else if (item is DirectoryInfo folder)
                foreach (var child in folder.EnumerateFileSystemInfos())
                    if (child.LinkTarget is null) Add(child, $"{name}/{child.Name}");
            if (all.Count > MaxFiles) throw new IOException($"That is more than {MaxFiles:n0} files. Zip the folder and send the zip.");
        }
        foreach (var path in paths)
        {
            FileSystemInfo item = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!item.Exists) throw new FileNotFoundException($"{Path.GetFileName(path)} is no longer there.", path);
            // A whole drive has a name like C:\.
            Add(item, item.Name.Trim('\\', '/', ':'));
        }
        return all;
    }

    /// <summary>Turns a path from the other computer into a safe relative one, or null when it is not acceptable.</summary>
    public static string? Safe(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 4096) return null;
        var parts = path.Split('/');
        if (parts.Length > 64) return null;
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i] is "" or "." or "..") return null;
            var name = new string([.. parts[i].Select(c => c < 32 || c == 127 || "<>:\"\\|?*".Contains(c) ? '_' : c)]).TrimEnd('.', ' ');
            if (name.Length > 200)
            {
                var ending = Path.GetExtension(name);
                if (ending.Length > 20) ending = "";
                name = name[..(200 - ending.Length)] + ending;
            }
            if (name.Length == 0 || Reserved.Contains(name.Split('.')[0].TrimEnd())) name = "_" + name;
            parts[i] = name;
        }
        return Path.Combine(parts);
    }

    /// <summary>The path itself, or with (2), (3) and so on when something is already there.</summary>
    public static string Unused(string path)
    {
        if (!Path.Exists(path)) return path;
        var folder = Path.GetDirectoryName(path)!;
        var (name, ending) = Directory.Exists(path) ? (Path.GetFileName(path), "") : (Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
        for (var i = 2; ; i++)
        {
            var next = Path.Combine(folder, $"{name} ({i}){ending}");
            if (!Path.Exists(next)) return next;
        }
    }

    /// <summary>A hidden folder beside the final place, so that moving the files there afterwards is instant.</summary>
    public static string CreateStaging(string folder)
    {
        Directory.CreateDirectory(folder);
        var staging = Directory.CreateDirectory(Path.Combine(folder, Staging + Guid.NewGuid().ToString("N")));
        staging.Attributes |= FileAttributes.Hidden;
        return staging.FullName;
    }

    public static long FreeSpace(string folder)
    {
        try { return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace; }
        catch (ArgumentException) { return long.MaxValue; }   // a network folder; writing will tell
    }

    /// <summary>Removes what an interrupted transfer left behind. Only call this while nothing is being received.</summary>
    public static void RemoveLeftovers(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var old in Directory.EnumerateDirectories(folder, Staging + "*")) Directory.Delete(old, recursive: true);
    }
}

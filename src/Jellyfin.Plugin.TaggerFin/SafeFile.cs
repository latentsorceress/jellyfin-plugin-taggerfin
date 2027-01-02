using System.Text.Json;

namespace Jellyfin.Plugin.TaggerFin;

/// <summary>Reads and writes the plugin's own data files.</summary>
internal static class SafeFile
{
    /// <summary>Writes beside the file and swaps it in, so a crash or a reader never meets half a file.</summary>
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Where a copy of <paramref name="path"/> goes under <paramref name="root"/>: its whole path, as folders.</summary>
    public static string CopyPath(string root, string path)
    {
        // "C:\Music" becomes "C\Music"; joined as it is, a path with a drive would replace the root.
        var relative = path.Length > 1 && path[1] == ':' && char.IsAsciiLetter(path[0]) ? path[0] + path[2..] : path.TrimStart('/', '\\');
        return Path.Combine(root, relative);
    }

    /// <summary>The file a copy made at <see cref="CopyPath"/> came from.</summary>
    public static string OriginalPath(string root, string copy, bool windows)
    {
        var relative = Path.GetRelativePath(root, copy);
        if (!windows)
        {
            return "/" + relative;
        }

        return relative.Length > 1 && (relative[1] is '\\' or '/') ? relative[0] + ":" + relative[1..] : @"\\" + relative;
    }

    /// <summary>The file's content; null when it is missing or can't be read.</summary>
    public static T? ReadJson<T>(string path)
        where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

using System.Text.Json;

namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>One thing TaggerFin did.</summary>
public sealed class LogEntry
{
    public DateTime Started { get; set; }

    public DateTime Finished { get; set; }

    /// <summary>"Scan", "Write", "Undo", "Purge", "Preview" or "Apply".</summary>
    public string Kind { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>"Done", "Failed" or "Cancelled".</summary>
    public string State { get; set; } = "Done";

    public string Message { get; set; } = string.Empty;

    /// <summary>More lines, such as what happened to each album of a write.</summary>
    public List<string> Details { get; set; } = [];
}

/// <summary>What TaggerFin did, newest last, one JSON object a line. Only the last <see cref="Kept"/> are kept.</summary>
public sealed class ActionLog
{
    public const int Kept = 500;

    private const int MaxDetails = 200;

    private readonly object _lock = new();
    private readonly Func<string> _path;

    public ActionLog()
        : this(() => Path.Combine(Plugin.Instance!.DataFolderPath, "actions.jsonl"))
    {
    }

    internal ActionLog(Func<string> path) => _path = path;

    /// <summary>Adds an entry. A log that can't be written never fails the action itself.</summary>
    public void Add(LogEntry entry)
    {
        if (entry.Details.Count > MaxDetails)
        {
            entry.Details = [.. entry.Details.Take(MaxDetails), $"… and {entry.Details.Count - MaxDetails} more"];
        }

        lock (_lock)
        {
            try
            {
                var path = _path();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllLines(path, [JsonSerializer.Serialize(entry)]);
                var lines = File.ReadAllLines(path);
                if (lines.Length > Kept + 100)
                {
                    var tmp = path + ".tmp";
                    File.WriteAllLines(tmp, lines[^Kept..]);
                    File.Move(tmp, path, overwrite: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>The newest entries first.</summary>
    public List<LogEntry> Latest(int count)
    {
        string[] lines;
        lock (_lock)
        {
            try
            {
                lines = File.Exists(_path()) ? File.ReadAllLines(_path()) : [];
            }
            catch (IOException)
            {
                lines = [];
            }
        }

        return lines.Reverse().Select(Parse).OfType<LogEntry>().Take(count).ToList();
    }

    private static LogEntry? Parse(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<LogEntry>(line);
        }
        catch (JsonException)
        {
            return null; // cut short by a crash or a full disk
        }
    }
}

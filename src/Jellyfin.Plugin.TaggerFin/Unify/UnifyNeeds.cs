using System.Text.Json;

namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>Which albums Jellyfin has under names or genres TaggerFin would change, as of the last scan, preview or apply.</summary>
public sealed class UnifyNeeds
{
    public const string AlbumArtists = "AlbumArtists";
    public const string Genres = "Genres";

    /// <summary>When a scan last checked the whole library (null: never).</summary>
    public DateTime? Checked { get; set; }

    /// <summary>The fields to change, per album. Albums with nothing to do are not listed.</summary>
    public Dictionary<Guid, List<string>> Albums { get; set; } = [];

    private static string FilePath => Path.Combine(Plugin.Instance!.DataFolderPath, "needs-unify.json");

    public static UnifyNeeds Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<UnifyNeeds>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new();
        }
    }

    public void Save()
    {
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>
    /// Takes in a run. Fields the run worked out for the whole library are replaced; for the others
    /// (a run limited to some artists, say) only what it applied is taken off. With <paramref name="only"/>,
    /// the run looked at just those albums and the rest stay as they were.
    /// </summary>
    public void Update(IReadOnlyCollection<string> wholeLibrary, IEnumerable<(Guid Album, string Field)> planned, IEnumerable<(Guid Album, string Field)> applied, IReadOnlySet<Guid>? only = null)
    {
        var done = applied.ToHashSet();
        var needs = Albums.SelectMany(a => a.Value.Select(f => (Album: a.Key, Field: f)))
            .Where(n => !wholeLibrary.Contains(n.Field) || only?.Contains(n.Album) == false)
            .Concat(planned.Where(p => wholeLibrary.Contains(p.Field)))
            .Where(n => !done.Contains(n));
        Albums = needs.Distinct().GroupBy(n => n.Album)
            .ToDictionary(g => g.Key, g => g.Select(n => n.Field).Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>"3 albums need unify", of the whole library or of <paramref name="only"/>.</summary>
    public string Describe(IReadOnlySet<Guid>? only = null)
    {
        var count = only is null ? Albums.Count : Albums.Keys.Count(only.Contains);
        return $"{count} {(count == 1 ? "album needs" : "albums need")} unify";
    }
}

namespace Jellyfin.Plugin.TaggerFin.Tagging;

/// <summary>The tag fields the Write tags tab can write, and which process each belongs to.</summary>
public static class TagFields
{
    public const string ProcessNamesGenres = "NamesGenres";
    public const string ProcessOther = "Other";

    public const string AlbumArtists = "AlbumArtists";
    public const string Genres = "Genres";
    public const string Artists = "Artists";
    public const string Album = "Album";
    public const string Title = "Title";
    public const string Year = "Year";
    public const string Numbers = "Numbers";
    public const string Cover = "Cover";

    /// <summary>What each process may write. Names and genres is always both of its fields.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ByProcess = new Dictionary<string, string[]>
    {
        [ProcessNamesGenres] = [AlbumArtists, Genres],
        [ProcessOther] = [Artists, Album, Title, Year, Numbers, Cover],
    };

    /// <summary>The snapshot keys each field changes; every other key must be the same after a write.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> SnapshotKeys = new Dictionary<string, string[]>
    {
        [AlbumArtists] = ["AlbumArtists"],
        [Genres] = ["Genres"],
        [Artists] = ["Performers"],
        [Album] = ["Album"],
        [Title] = ["Title"],
        [Year] = ["Year"],
        [Numbers] = ["Track", "Disc"],
        [Cover] = ["FrontCover"],
    };

    /// <summary>
    /// The fields a request may write: the process's own fields, limited to those asked for
    /// (names and genres always writes both). Unknown fields and processes give an empty list.
    /// </summary>
    public static string[] Allowed(string process, IEnumerable<string>? asked)
    {
        if (!ByProcess.TryGetValue(process, out var fields))
        {
            return [];
        }

        if (process == ProcessNamesGenres)
        {
            return fields;
        }

        var want = new HashSet<string>(asked ?? [], StringComparer.OrdinalIgnoreCase);
        return fields.Where(want.Contains).ToArray();
    }

    /// <summary>
    /// Keys that differ between two snapshots, other than those the written fields may change.
    /// Empty means the write touched nothing it should not have.
    /// </summary>
    public static List<string> UnexpectedChanges(
        IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after, IEnumerable<string> written)
    {
        var allowed = new HashSet<string>(written.SelectMany(f => SnapshotKeys.TryGetValue(f, out var k) ? k : []), StringComparer.Ordinal);
        return before.Keys.Union(after.Keys)
            .Where(k => !allowed.Contains(k))
            .Where(k => before.GetValueOrDefault(k) != after.GetValueOrDefault(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Several values as one comparable string.</summary>
    public static string Join(IEnumerable<string>? values) =>
        string.Join("; ", (values ?? []).Select(v => v.Trim()).Where(v => v.Length > 0));
}

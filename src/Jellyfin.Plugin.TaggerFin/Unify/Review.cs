namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>What a run covers.</summary>
public enum RunScope
{
    /// <summary>After a library scan or from Scheduled Tasks: album artists, plus genres if that setting is on.</summary>
    Automatic,

    /// <summary>The Album artists page's own run: album artists only.</summary>
    AlbumArtists,

    /// <summary>The Genres page's own run: genres only.</summary>
    Genres,

    /// <summary>A scan's look at both pages: refreshes their lists and which albums need unify. Never changes anything.</summary>
    Check,

    /// <summary>Writes the album artists and genres Jellyfin has now into every album.nfo (nothing in Jellyfin changes).</summary>
    NfoFiles,
}

/// <summary>
/// Limits a run to one row of a review list: one rename (<see cref="From"/> → <see cref="To"/>) or
/// one artist's genres (<see cref="Artist"/>). Everything else is planned and listed as usual, but left alone.
/// With <see cref="Albums"/> (a check of newly added albums), only those albums are looked at and listed.
/// </summary>
public sealed record RunFilter(
    string? From, string? To, string? Artist, bool RulesOnly = false, IReadOnlySet<string>? Artists = null, IReadOnlySet<string>? Froms = null, IReadOnlySet<Guid>? Albums = null)
{
    /// <summary>True when the run is limited at all.</summary>
    public bool Limited => From is not null || Artist is not null || RulesOnly || Artists is not null || Froms is not null || Albums is not null;

    /// <summary>With <see cref="Froms"/>: only renames of these spellings to <see cref="To"/> (a look-alike merge).</summary>
    public bool AllowsRename(string from, string to, bool fromRule) =>
        (!RulesOnly || fromRule)
        && (From is null || (string.Equals(From, from, StringComparison.Ordinal) && string.Equals(To, to, StringComparison.Ordinal)))
        && (Froms is null || (Froms.Contains(from) && string.Equals(To, to, StringComparison.Ordinal)));

    public bool AllowsGenres(string artist, bool fromPage) =>
        (!RulesOnly || !fromPage)
        && (Artist is null || string.Equals(Artist, artist, StringComparison.OrdinalIgnoreCase))
        && (Artists is null || Artists.Contains(artist));
}

/// <summary>One proposed album artist rename, as listed on the Album artists page.</summary>
public sealed class AlbumArtistReviewItem
{
    public string From { get; set; } = string.Empty;

    public string To { get; set; } = string.Empty;

    /// <summary>How it matched: Manual, MusicBrainzId, Name or Alias.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Album and song credits with this spelling.</summary>
    public int Credits { get; set; }

    /// <summary>Filled in when the list is served, from the current settings.</summary>
    public bool Skipped { get; set; }
}

/// <summary>One genre and how many of an artist's albums have it now.</summary>
public sealed class GenreCount
{
    public string Name { get; set; } = string.Empty;

    public int Albums { get; set; }

    /// <summary>What the genre mapping turns it into (only filled in by the all-genres list).</summary>
    public string[]? MapsTo { get; set; }

    /// <summary>Why the genre looks wrong (only filled in by the all-genres list); empty if it looks fine.</summary>
    public List<string>? Flags { get; set; }
}

/// <summary>A genre the chooser suggests adding, and why.</summary>
public sealed class GenreSuggestion
{
    public string Name { get; set; } = string.Empty;

    public string Why { get; set; } = string.Empty;
}

/// <summary>One album artist's genres, as listed on the Genres page.</summary>
public sealed class GenreReviewItem
{
    /// <summary>Genres to consider adding (filled in by the chooser only).</summary>
    public List<GenreSuggestion> Suggestions { get; set; } = [];

    public string Artist { get; set; } = string.Empty;

    /// <summary>The genres a genre run would give this artist's albums and songs; empty when there is nothing to give.</summary>
    public string[] Genres { get; set; } = [];

    /// <summary>Where <see cref="Genres"/> comes from: "Your choice", "Artist page" or "None".</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>All of this artist's albums.</summary>
    public int TotalAlbums { get; set; }

    /// <summary>Albums whose genres would change.</summary>
    public int Albums { get; set; }

    /// <summary>Songs whose genres would change.</summary>
    public int Songs { get; set; }

    /// <summary>Every genre on this artist's albums now, most albums first: what the genre chooser offers.</summary>
    public List<GenreCount> AlbumGenres { get; set; } = [];

    /// <summary>The genres the artist's Jellyfin page has.</summary>
    public string[] PageGenres { get; set; } = [];

    /// <summary>MusicBrainz's two most-voted genres for the artist, mapped like any other; empty when it has none.</summary>
    public string[] TopGenres { get; set; } = [];

    public bool Skipped { get; set; }

    public bool Overridden { get; set; }
}

/// <summary>A review list as saved by a run.</summary>
public sealed class ReviewFile<T>
{
    public DateTime Generated { get; set; }

    /// <summary>True when the run that made it changed the library.</summary>
    public bool Applied { get; set; }

    public List<T> Items { get; set; } = [];
}

/// <summary>Where a run is, for the settings page to show.</summary>
public sealed class RunStatus
{
    public bool Running { get; set; }

    public string Scope { get; set; } = string.Empty;

    public bool Apply { get; set; }

    public double Progress { get; set; }

    public DateTime? Started { get; set; }

    public DateTime? Finished { get; set; }

    public string? Message { get; set; }
}

/// <summary>Placeholder names that "Skip unknowns" keeps out of every change.</summary>
public static class Placeholders
{
    private static readonly HashSet<string> ArtistKeys = new(StringComparer.Ordinal)
    {
        "unknown", "unknownartist", "unknownalbumartist", "unknownartists", "noartist", "noalbumartist",
        "artist", "albumartist", "none", "na", "null", "untitled", "anonymous", "various", "va",
    };

    private static readonly HashSet<string> GenreKeys = new(StringComparer.Ordinal)
    {
        "unknown", "unknowngenre", "other", "none", "misc", "miscellaneous", "genre", "na", "null", "unclassifiable",
    };

    /// <summary>True for "[unknown]", "Unknown Artist", "[no artist]", "" and the like.</summary>
    public static bool IsArtist(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        // MusicBrainz's special-purpose artists are all in brackets: [unknown], [anonymous], [no artist]…
        if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
        {
            return true;
        }

        var key = NameNormalizer.Key(trimmed);
        if (key.Length == 0)
        {
            return true;
        }

        // The key drops a leading "The", but "The Unknown" is a band, not a placeholder.
        return !trimmed.StartsWith("the ", StringComparison.OrdinalIgnoreCase) && ArtistKeys.Contains(key);
    }

    /// <summary>True when every genre in the list is a placeholder (or the list is empty).</summary>
    public static bool AreAllGenres(IEnumerable<string> genres) =>
        genres.All(g => { var k = NameNormalizer.Key(g); return k.Length == 0 || GenreKeys.Contains(k); });
}

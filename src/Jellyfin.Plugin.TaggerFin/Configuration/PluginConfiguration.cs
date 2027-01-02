using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.TaggerFin.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// When true, runs only report what they would change. Nothing in the library is touched.
    /// </summary>
    public bool DryRun { get; set; } = true;

    /// <summary>Run automatically at the end of every library scan.</summary>
    public bool RunAfterLibraryScan { get; set; } = true;

    /// <summary>
    /// After a library scan, albums added since the previous scan get your rules, skips and genre
    /// choices straight away, even while Dry run is on.
    /// </summary>
    public bool ApplyToNewAlbums { get; set; } = true;

    /// <summary>
    /// Also put the new album artists (and genres) into each changed album's album.nfo, so a
    /// metadata refresh from the files keeps them. Only album.nfo files that already exist are changed.
    /// </summary>
    public bool WriteNfoFiles { get; set; } = true;

    /// <summary>
    /// Genre mapping rules, one per line: <c>metal => Metal</c> renames, <c>melodic, death => +Metal</c>
    /// adds Metal to any genre list with one of those words. Lines starting with # are notes.
    /// </summary>
    public string GenreMapText { get; set; } = string.Empty;

    /// <summary>All-lower-case genres get capital letters: "melodic death metal" → "Melodic Death Metal".</summary>
    public bool CapitaliseGenres { get; set; } = true;

    /// <summary>"Rock; Metal" as one genre becomes two (split on ; and |).</summary>
    public bool SplitJoinedGenres { get; set; } = true;

    /// <summary>Number-only genres ("17", "(17)") become their old ID3 name (Rock), or go if unknown.</summary>
    public bool FixNumberGenres { get; set; } = true;

    /// <summary>
    /// The genres on an artist's Jellyfin page replace their albums' own genres (unless you chose
    /// genres for that artist). Off: albums keep their own genres, with the mapping applied.
    /// </summary>
    public bool UseArtistPageGenres { get; set; } = true;

    /// <summary>
    /// Where artist names come from: "MusicBrainz" (default) or "Discogs". With Discogs, MusicBrainz
    /// still identifies each artist; Discogs gives the name.
    /// </summary>
    public string NameSource { get; set; } = "MusicBrainz";

    /// <summary>Discogs personal access token: optional, allows searching by name and 60 requests a minute.</summary>
    public string DiscogsToken { get; set; } = string.Empty;

    /// <summary>Pause between Discogs requests. Discogs allows 25 a minute without a token, 60 with.</summary>
    public int DiscogsRequestDelayMs { get; set; } = 2500;

    /// <summary>The Write tags tab may change music files. Off until you turn it on.</summary>
    public bool TagWritingEnabled { get; set; }

    /// <summary>Read new songs' tags (read only) shortly after they are added, not only at night.</summary>
    public bool ScanAddedMusic { get; set; } = true;

    /// <summary>How long backups of files the Write tags tab changed are kept, in days.</summary>
    public int TagBackupDays { get; set; } = 30;

    /// <summary>Albums written by the Write tags tab, so they are not written again.</summary>
    public List<WrittenAlbum> WrittenAlbums { get; set; } = [];

    /// <summary>When the previous automatic run started: albums Jellyfin added after this are "new".</summary>
    public DateTime? NewAlbumsSinceUtc { get; set; }

    /// <summary>
    /// Give every song its album's album artist, so one album never shows two album artists.
    /// </summary>
    public bool SongsFollowAlbum { get; set; } = true;

    /// <summary>
    /// When the artist's MusicBrainz name is not in Latin script (久石譲), use its English alias (Joe Hisaishi).
    /// </summary>
    public bool PreferLatinNames { get; set; } = true;

    /// <summary>
    /// Copy the album artist's genres (as Jellyfin has them on the artist page) onto
    /// each album and its songs, replacing the album's own genres.
    /// </summary>
    public bool OverrideAlbumGenresFromArtist { get; set; }

    /// <summary>Match names against MusicBrainz aliases, not only canonical names.</summary>
    public bool UseMusicBrainzAliases { get; set; } = true;

    public string MusicBrainzBaseUrl { get; set; } = "https://musicbrainz.org";

    /// <summary>Minimum delay between MusicBrainz requests. Their public server allows one a second.</summary>
    public int MusicBrainzRequestDelayMs { get; set; } = 1100;

    /// <summary>How long a fetched MusicBrainz artist is reused before it is fetched again.</summary>
    public int CacheDays { get; set; } = 30;

    /// <summary>
    /// Manual rules, one per line: <c>variant =&gt; Canonical Name</c>. These win over everything else.
    /// </summary>
    public string ManualAliases { get; set; } = string.Empty;

    /// <summary>
    /// Never rename to or from placeholder artists ([unknown], Unknown Artist, [no artist]…),
    /// and never set a genre list that is only placeholders (Unknown, Other…).
    /// </summary>
    public bool SkipUnknown { get; set; } = true;

    /// <summary>Album artist renames the user ticked "Skip" for on the Album artists page.</summary>
    public List<SkippedRename> SkippedAlbumArtistRenames { get; set; } = [];

    /// <summary>Album artists whose genres the user ticked "Skip" for on the Genres page.</summary>
    public List<string> SkippedGenreArtists { get; set; } = [];

    /// <summary>Genres the user chose for an album artist on the Genres page; these win over the artist page's genres.</summary>
    public List<GenreOverride> GenreOverrides { get; set; } = [];

    /// <summary>Summary of the last run, shown on the settings page.</summary>
    public string LastRunReport { get; set; } = string.Empty;
}

/// <summary>One skipped album artist rename: <see cref="From"/> stays, instead of becoming <see cref="To"/>.</summary>
public class SkippedRename
{
    public string From { get; set; } = string.Empty;

    public string To { get; set; } = string.Empty;
}

/// <summary>The genres every album and song of <see cref="Artist"/> should have.</summary>
public class GenreOverride
{
    public string Artist { get; set; } = string.Empty;

    public List<string> Genres { get; set; } = [];
}

/// <summary>An album the Write tags tab wrote, and by which process.</summary>
public class WrittenAlbum
{
    public Guid AlbumId { get; set; }

    /// <summary>"NamesGenres" or "Other".</summary>
    public string Process { get; set; } = string.Empty;

    public DateTime Written { get; set; }

    public string Batch { get; set; } = string.Empty;
}

using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.TaggerFin.Configuration;
using Jellyfin.Plugin.TaggerFin.Tagging;
using Jellyfin.Plugin.TaggerFin.Unify;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.TaggerFin.Api;

/// <summary>Request to skip or un-skip one row of a review list.</summary>
/// <summary>Ticks or unticks every row of a tab that matches its search and filter.</summary>
public sealed class SkipAllRequest
{
    /// <summary>"AlbumArtist" or "Genre".</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>True unticks (skips) them all; false ticks them all.</summary>
    public bool Skipped { get; set; }

    public string? Search { get; set; }

    public string Show { get; set; } = "all";
}

public sealed class SkipRequest
{
    /// <summary>"AlbumArtist" or "Genre".</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Album artist rename: old spelling.</summary>
    public string? From { get; set; }

    /// <summary>Album artist rename: new name.</summary>
    public string? To { get; set; }

    /// <summary>Genre row: the album artist.</summary>
    public string? Artist { get; set; }

    public bool Skipped { get; set; }
}

/// <summary>Request to add or change a manual rule.</summary>
/// <summary>Merge look-alike album artist names into one.</summary>
public sealed class MergeRequest
{
    /// <summary>The spelling to keep.</summary>
    public string Keep { get; set; } = string.Empty;

    /// <summary>The spellings to turn into it.</summary>
    public List<string> Others { get; set; } = [];
}

public sealed class RuleRequest
{
    /// <summary>Left side: the spelling to catch (matched loosely).</summary>
    public string Variant { get; set; } = string.Empty;

    /// <summary>Right side: the name to show, used exactly.</summary>
    public string Canonical { get; set; } = string.Empty;

    /// <summary>When editing, the rule's left side before the edit.</summary>
    public string? Replacing { get; set; }
}

/// <summary>Request to choose the genres for every album and song of one album artist.</summary>
public sealed class GenreChoiceRequest
{
    public string Artist { get; set; } = string.Empty;

    /// <summary>The genres to use, in order. Empty clears the choice (back to the artist page's genres).</summary>
    public List<string> Genres { get; set; } = [];
}

/// <summary>A batch for the Write tags tab.</summary>
public sealed class TagRequest
{
    /// <summary>"NamesGenres" or "Other".</summary>
    public string Process { get; set; } = string.Empty;

    /// <summary>For "Other": which fields (Artists, Album, Title, Year, Numbers, Cover).</summary>
    public List<string> Fields { get; set; } = [];

    public List<Guid> AlbumIds { get; set; } = [];

    /// <summary>Must be "WRITE" to write.</summary>
    public string? Confirm { get; set; }
}

/// <summary>One album in the Write tags picker.</summary>
public sealed class TagAlbum
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string AlbumArtist { get; set; } = string.Empty;

    public int? Year { get; set; }

    public DateTime? Written { get; set; }

    /// <summary>From the last file scan: files whose tags differ from Jellyfin for this process (null: not scanned).</summary>
    public int? Differ { get; set; }

    public int Files { get; set; }

    /// <summary>Which fields differ, with file counts, e.g. "AlbumArtists 12, Genres 3".</summary>
    public string DifferFields { get; set; } = string.Empty;

    /// <summary>album.nfo against Jellyfin: "matches", "differs" or "none".</summary>
    public string? Nfo { get; set; }

    public DateTime? Scanned { get; set; }

    /// <summary>The album's genres in Jellyfin.</summary>
    public string[] Genres { get; set; } = [];

    /// <summary>The fields of this process that differ in at least one file.</summary>
    public List<string> DifferIn { get; set; } = [];

    /// <summary>What TaggerFin would still change in Jellyfin: "AlbumArtists", "Genres" (null: no scan yet).</summary>
    public List<string>? NeedsUnify { get; set; }

    /// <summary>1990 for 1994; 0 when Jellyfin has no year.</summary>
    public int Decade => Year is > 0 ? Year.Value / 10 * 10 : 0;
}

/// <summary>The Write tags filter menu. Ticks in one group widen it; every group with ticks must match.</summary>
public sealed class TagFilter
{
    public List<string> Artists { get; set; } = [];

    public List<string> Genres { get; set; } = [];

    public List<int> Decades { get; set; } = [];

    public List<string> Fields { get; set; } = [];

    /// <summary>"matches", "differs" or "none".</summary>
    public List<string> Nfo { get; set; } = [];

    public bool Matches(TagAlbum a) =>
        (Artists.Count == 0 || Artists.Contains(a.AlbumArtist, StringComparer.OrdinalIgnoreCase))
        && (Genres.Count == 0 || a.Genres.Any(g => Genres.Contains(g, StringComparer.OrdinalIgnoreCase)))
        && (Decades.Count == 0 || Decades.Contains(a.Decade))
        && (Fields.Count == 0 || a.DifferIn.Any(Fields.Contains))
        && (Nfo.Count == 0 || (a.Nfo is not null && Nfo.Contains(a.Nfo)));

    /// <summary>Reads the menu's JSON; null when it is not valid.</summary>
    public static TagFilter? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new TagFilter();
        }

        try
        {
            return JsonSerializer.Deserialize<TagFilter>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>One line of the filter menu.</summary>
public sealed class FilterOption
{
    public string Value { get; set; } = string.Empty;

    public int Albums { get; set; }
}

/// <summary>What the filter menu offers for the current search and view.</summary>
public sealed class TagFilterOptions
{
    public List<FilterOption> Artists { get; set; } = [];

    public List<FilterOption> Genres { get; set; } = [];

    public List<FilterOption> Decades { get; set; } = [];

    public List<FilterOption> Fields { get; set; } = [];

    public List<FilterOption> Nfo { get; set; } = [];
}

/// <summary>Unsaved mapping text and genres to run it on.</summary>
public sealed class GenreMapTry
{
    public string Text { get; set; } = string.Empty;

    public List<string> Genres { get; set; } = [];
}

/// <summary>The manual rules as text, for the text editor.</summary>
public sealed class RulesText
{
    public string Text { get; set; } = string.Empty;
}

/// <summary>A line of the rules text that is not a rule, a note or blank.</summary>
public sealed class RuleProblem
{
    public int Line { get; set; }

    public string Message { get; set; } = string.Empty;
}

/// <summary>Request to start a run from the settings page.</summary>
public sealed class RunRequest
{
    /// <summary>"AlbumArtists", "Genres" or "Automatic".</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>True changes the library; false previews.</summary>
    public bool Apply { get; set; }

    /// <summary>Only this rename (with <see cref="To"/>): the old spelling.</summary>
    public string? From { get; set; }

    public string? To { get; set; }

    /// <summary>Only this album artist's genres.</summary>
    public string? Artist { get; set; }

    /// <summary>Only what your rules produce: manual renames, genre mapping and genre rules.</summary>
    public bool RulesOnly { get; set; }

    /// <summary>Genres: only the artists the Genres tab shows with this sub-tab ("show") and search.</summary>
    public string? Show { get; set; }

    public string? Search { get; set; }
}

/// <summary>One page of a review list.</summary>
public sealed class ReviewPage<T>
{
    public DateTime? Generated { get; set; }

    public bool Applied { get; set; }

    public int Total { get; set; }

    public int TotalSkipped { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }

    public int Pages { get; set; }

    public List<T> Items { get; set; } = [];
}

/// <summary>Review lists, skips and runs for the settings page. Administrators only.</summary>
[ApiController]
[Route("TaggerFin")]
[Authorize(Policy = "RequiresElevation")]
[Produces("application/json")]
public class TaggerFinController : ControllerBase
{
    private static readonly int[] PageSizes = [10, 20, 50, 100];
    private const int AllRows = int.MaxValue;
    private readonly TagUnifier _unifier;
    private readonly ILibraryManager _libraryManager;
    private readonly FileTagger _tagger;

    private readonly MusicBrainz.MusicBrainzClient _musicBrainz;

    public TaggerFinController(TagUnifier unifier, ILibraryManager libraryManager, FileTagger tagger, MusicBrainz.MusicBrainzClient musicBrainz)
    {
        _musicBrainz = musicBrainz;
        _unifier = unifier;
        _libraryManager = libraryManager;
        _tagger = tagger;
    }

    private static PluginConfiguration Config => Plugin.Instance!.Configuration;

    /// <summary>Proposed album artist renames from the last album artist run.</summary>
    /// <param name="page">1-based page.</param>
    /// <param name="pageSize">10, 20, 50 or 100.</param>
    /// <param name="search">Matches old or new name.</param>
    /// <param name="show">all, active (not skipped) or skipped.</param>
    [HttpGet("Review/AlbumArtists")]
    public ActionResult<ReviewPage<AlbumArtistReviewItem>> AlbumArtists(
        int page = 1, int pageSize = 20, string? search = null, string show = "all")
    {
        var file = Read<AlbumArtistReviewItem>(TagUnifier.AlbumArtistReviewPath);
        var skipped = Config.SkippedAlbumArtistRenames.Select(r => (r.From, r.To)).ToHashSet();
        foreach (var item in file?.Items ?? [])
        {
            item.Skipped = skipped.Contains((item.From, item.To));
        }

        return Page(file, page, pageSize, i => i.Skipped,
            i => (Matches(search, i.From) || Matches(search, i.To)) && Show(show, i.Skipped));
    }

    /// <summary>Proposed genres per album artist from the last genre run.</summary>
    [HttpGet("Review/Genres")]
    public ActionResult<ReviewPage<GenreReviewItem>> Genres(
        int page = 1, int pageSize = 20, string? search = null, string show = "all")
    {
        var file = Read<GenreReviewItem>(TagUnifier.GenreReviewPath);
        var skipped = new HashSet<string>(Config.SkippedGenreArtists, StringComparer.OrdinalIgnoreCase);
        var chosen = Config.GenreOverrides.Where(o => o.Genres.Count > 0)
            .ToDictionary(o => o.Artist, o => o.Genres, StringComparer.OrdinalIgnoreCase);
        foreach (var item in file?.Items ?? [])
        {
            item.Skipped = skipped.Contains(item.Artist);
            // Choices made since the last run show straight away; counts update on the next Preview.
            if (chosen.TryGetValue(item.Artist, out var genres))
            {
                (item.Genres, item.From, item.Overridden) = ([.. genres], "Your choice", true);
            }
            else if (item.Overridden)
            {
                (item.Genres, item.From, item.Overridden) = (item.PageGenres, item.PageGenres.Length > 0 ? "Artist page" : "None", false);
            }
        }

        var result = Page(file, page, pageSize, i => i.Skipped,
            i => (Matches(search, i.Artist) || i.Genres.Any(g => Matches(search, g))) && show switch
            {
                "active" => !i.Skipped && i.Albums + i.Songs > 0,
                "skipped" => i.Skipped,
                "chosen" => i.Overridden,
                "changes" => i.Albums + i.Songs > 0,
                // The three sub-tabs: nothing chosen yet but something would change; chosen but not
                // (fully) applied; chosen and every album already has it.
                "notdone" => !i.Overridden && i.Albums + i.Songs > 0,
                "pending" => i.Overridden && i.Albums + i.Songs > 0,
                "applied" => i.Overridden && i.Albums + i.Songs == 0,
                _ => true,
            });
        var open = result.Items.Where(i => !i.Overridden).ToList();
        if (open.Count > 0)
        {
            var albums = _tagger.Albums();
            var byArtist = albums.Where(a => a.AlbumArtists.Count > 0)
                .ToLookup(a => a.AlbumArtists[0], StringComparer.OrdinalIgnoreCase);
            var map = Map();
            var spelling = Spelling(albums);
            foreach (var item in open)
            {
                item.TopGenres = TopGenres(MusicBrainzGenres(item.Artist, byArtist[item.Artist]), map, spelling);
            }
        }

        return result;
    }

    private static GenreMap Map() =>
        new(Config.GenreMapText, Config.CapitaliseGenres, Config.SplitJoinedGenres, Config.FixNumberGenres);

    /// <summary>Each genre in the library, in any case, to the way most albums write it.</summary>
    private static Dictionary<string, string> Spelling(IEnumerable<MusicAlbum> albums) =>
        albums.SelectMany(a => a.Genres).GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.GroupBy(x => x, StringComparer.Ordinal).OrderByDescending(x => x.Count()).First().Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>The artist's MusicBrainz genres, most-voted first, from what earlier runs fetched.</summary>
    private List<string> MusicBrainzGenres(string artist, IEnumerable<MusicAlbum> albums)
    {
        var mbid = _libraryManager.GetArtist(artist)?.GetProviderId(MediaBrowser.Model.Entities.MetadataProvider.MusicBrainzArtist);
        if (string.IsNullOrEmpty(mbid))
        {
            mbid = albums.Select(a => a.GetProviderId(MediaBrowser.Model.Entities.MetadataProvider.MusicBrainzAlbumArtist)).FirstOrDefault(id => !string.IsNullOrEmpty(id));
        }

        return string.IsNullOrEmpty(mbid) ? [] : _musicBrainz.GetCached(mbid.Split('/')[0])?.Genres ?? [];
    }

    private static string[] TopGenres(List<string> genres, GenreMap map, Dictionary<string, string> spelling) =>
        map.Top(genres, 2).Select(g => spelling.GetValueOrDefault(g) ?? g).ToArray();

    /// <summary>Skips (or un-skips) one row. Saved straight away; applies from the next run.</summary>
    [HttpPost("Skip")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult Skip([FromBody] SkipRequest request)
    {
        var plugin = Plugin.Instance!;
        var cfg = plugin.Configuration;
        if (string.Equals(request.Kind, "AlbumArtist", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(request.From) && !string.IsNullOrEmpty(request.To))
        {
            cfg.SkippedAlbumArtistRenames.RemoveAll(r => r.From == request.From && r.To == request.To);
            if (request.Skipped)
            {
                cfg.SkippedAlbumArtistRenames.Add(new SkippedRename { From = request.From, To = request.To });
            }
        }
        else if (string.Equals(request.Kind, "Genre", StringComparison.OrdinalIgnoreCase)
                 && !string.IsNullOrEmpty(request.Artist))
        {
            cfg.SkippedGenreArtists.RemoveAll(a => string.Equals(a, request.Artist, StringComparison.OrdinalIgnoreCase));
            if (request.Skipped)
            {
                cfg.SkippedGenreArtists.Add(request.Artist);
            }
        }
        else
        {
            return BadRequest("Kind must be AlbumArtist (with From and To) or Genre (with Artist).");
        }

        plugin.SaveConfiguration();
        return NoContent();
    }

    /// <summary>Ticks or unticks every row matching the tab's search and filter, on every page. Returns how many.</summary>
    [HttpPost("SkipAll")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<int> SkipAll([FromBody] SkipAllRequest request)
    {
        var plugin = Plugin.Instance!;
        var cfg = plugin.Configuration;
        int count;
        if (string.Equals(request.Kind, "AlbumArtist", StringComparison.OrdinalIgnoreCase))
        {
            var rows = AlbumArtists(1, AllRows, request.Search, request.Show).Value!.Items;
            var keys = rows.Select(r => (r.From, r.To)).ToHashSet();
            cfg.SkippedAlbumArtistRenames.RemoveAll(r => keys.Contains((r.From, r.To)));
            if (request.Skipped)
            {
                cfg.SkippedAlbumArtistRenames.AddRange(rows.Select(r => new SkippedRename { From = r.From, To = r.To }));
            }

            count = rows.Count;
        }
        else if (string.Equals(request.Kind, "Genre", StringComparison.OrdinalIgnoreCase))
        {
            var rows = Genres(1, AllRows, request.Search, request.Show).Value!.Items;
            var artists = new HashSet<string>(rows.Select(r => r.Artist), StringComparer.OrdinalIgnoreCase);
            cfg.SkippedGenreArtists.RemoveAll(artists.Contains);
            if (request.Skipped)
            {
                cfg.SkippedGenreArtists.AddRange(artists);
            }

            count = rows.Count;
        }
        else
        {
            return BadRequest("Kind must be AlbumArtist or Genre.");
        }

        plugin.SaveConfiguration();
        return count;
    }

    /// <summary>One page of manual rules, in the order they are written.</summary>
    [HttpGet("Rules")]
    public ActionResult<ReviewPage<ManualRule>> Rules(int page = 1, int pageSize = 20, string? search = null)
    {
        var file = new ReviewFile<ManualRule> { Items = RuleText.List(Config.ManualAliases) };
        var result = Page(file, page, pageSize, _ => false,
            r => Matches(search, r.Variant) || Matches(search, r.Canonical));
        result.Generated = null;
        return result;
    }

    /// <summary>Adds a rule, or replaces the one that catches the same names. Applies from the next run.</summary>
    [HttpPost("Rules")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult SaveRule([FromBody] RuleRequest request)
    {
        var plugin = Plugin.Instance!;
        try
        {
            plugin.Configuration.ManualAliases = RuleText.Upsert(
                plugin.Configuration.ManualAliases, request.Variant, request.Canonical, request.Replacing);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }

        plugin.SaveConfiguration();
        return NoContent();
    }

    /// <summary>Deletes the rule that catches <paramref name="variant"/>.</summary>
    [HttpDelete("Rules")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult DeleteRule([FromQuery] string variant)
    {
        var plugin = Plugin.Instance!;
        plugin.Configuration.ManualAliases = RuleText.Remove(plugin.Configuration.ManualAliases, variant);
        plugin.SaveConfiguration();
        return NoContent();
    }

    /// <summary>The manual rules as text, comments and all.</summary>
    [HttpGet("Rules/Text")]
    public ActionResult<RulesText> GetRulesText() => new RulesText { Text = Config.ManualAliases ?? string.Empty };

    /// <summary>Lines that are not rules, notes or blank. Nothing is saved.</summary>
    [HttpPost("Rules/Check")]
    public ActionResult<List<RuleProblem>> CheckRules([FromBody] RulesText body) => RuleText.Problems(body.Text)
        .Select(p => new RuleProblem { Line = p.Line, Message = p.Message }).ToList();

    /// <summary>Replaces all manual rules with this text. Refused, with the problems, if any line is not valid.</summary>
    [HttpPut("Rules/Text")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult SaveRulesText([FromBody] RulesText body)
    {
        var problems = RuleText.Problems(body.Text);
        if (problems.Count > 0)
        {
            return BadRequest(problems.Select(p => new RuleProblem { Line = p.Line, Message = p.Message }).ToList());
        }

        var plugin = Plugin.Instance!;
        plugin.Configuration.ManualAliases = (body.Text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
        plugin.SaveConfiguration();
        return NoContent();
    }

    /// <summary>The genre mapping as text, notes and all.</summary>
    [HttpGet("GenreMap/Text")]
    public ActionResult<RulesText> GetGenreMap() => new RulesText { Text = Config.GenreMapText ?? string.Empty };

    /// <summary>Lines of genre mapping text that are not rules, notes or blank. Nothing is saved.</summary>
    [HttpPost("GenreMap/Check")]
    public ActionResult<List<RuleProblem>> CheckGenreMap([FromBody] RulesText body) => GenreMap.Problems(body.Text)
        .Select(p => new RuleProblem { Line = p.Line, Message = p.Message }).ToList();

    /// <summary>Replaces the genre mapping. Refused, with the problems, if any line is not valid.</summary>
    [HttpPut("GenreMap/Text")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult SaveGenreMap([FromBody] RulesText body)
    {
        var problems = GenreMap.Problems(body.Text);
        if (problems.Count > 0)
        {
            return BadRequest(problems.Select(p => new RuleProblem { Line = p.Line, Message = p.Message }).ToList());
        }

        var plugin = Plugin.Instance!;
        plugin.Configuration.GenreMapText = (body.Text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
        plugin.SaveConfiguration();
        return NoContent();
    }

    /// <summary>What unsaved mapping text does to a list of genres, for the editor's "Try it" box.</summary>
    [HttpPost("GenreMap/Try")]
    public ActionResult<string[]> TryGenreMap([FromBody] GenreMapTry body) =>
        new GenreMap(body.Text, Config.CapitaliseGenres, Config.SplitJoinedGenres, Config.FixNumberGenres).Apply(body.Genres);

    /// <summary>Every genre on an album in the library, with how many albums have it, most used first.</summary>
    [HttpGet("Genres/All")]
    public ActionResult<List<GenreCount>> AllGenres()
    {
        var map = new GenreMap(Config.GenreMapText, Config.CapitaliseGenres, Config.SplitJoinedGenres, Config.FixNumberGenres);
        var genres = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.MusicAlbum],
            Recursive = true,
            IsVirtualItem = false,
        }).SelectMany(a => a.Genres.Distinct(StringComparer.Ordinal))
            .GroupBy(g => g, StringComparer.Ordinal)
            .Select(g => new GenreCount { Name = g.Key, Albums = g.Count(), MapsTo = [.. map.Apply([g.Key])] })
            .OrderByDescending(g => g.Albums).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var names = genres.Select(g => g.Name).ToList();
        foreach (var g in genres)
        {
            g.Flags = GenreMap.Flags(g.Name, names);
        }

        return genres;
    }

    /// <summary>Every genre rule, with the genres on the artist's albums from the last genre run.</summary>
    [HttpGet("GenreChoices")]
    public ActionResult<List<GenreReviewItem>> GenreChoices()
    {
        var review = (Read<GenreReviewItem>(TagUnifier.GenreReviewPath)?.Items ?? [])
            .GroupBy(i => i.Artist, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return Config.GenreOverrides.Where(o => o.Genres.Count > 0)
            .OrderBy(o => o.Artist, StringComparer.OrdinalIgnoreCase)
            .Select(o => Choice(o.Artist, review.GetValueOrDefault(o.Artist), o.Genres))
            .ToList();
    }

    /// <summary>One album artist's genres, ready for the chooser. The genres on their albums are counted now.</summary>
    [HttpGet("GenreChoices/One")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<GenreReviewItem> GenreChoice(string artist)
    {
        var albums = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.MusicAlbum],
            Recursive = true,
            IsVirtualItem = false,
        }).OfType<MusicAlbum>()
            .Where(a => a.AlbumArtists.Count > 0 && string.Equals(a.AlbumArtists[0], artist, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (albums.Count == 0)
        {
            return NotFound();
        }

        var name = albums[0].AlbumArtists[0];
        var allAlbums = _tagger.Albums();
        var chosen = Config.GenreOverrides.FirstOrDefault(o => string.Equals(o.Artist, name, StringComparison.OrdinalIgnoreCase));
        var page = _libraryManager.GetArtist(name)?.Genres ?? [];
        var item = Choice(name, null, chosen?.Genres ?? []);
        item.TotalAlbums = albums.Count;
        item.PageGenres = page;
        item.AlbumGenres = albums.SelectMany(a => a.Genres.Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
            .Select(g => new GenreCount { Name = g.First(), Albums = g.Count() })
            .OrderByDescending(g => g.Albums).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (item.Genres.Length == 0)
        {
            item.Genres = page;
        }

        var fromMusicBrainz = MusicBrainzGenres(name, albums);
        item.TopGenres = TopGenres(fromMusicBrainz, Map(), Spelling(allAlbums));
        item.Suggestions = Suggest(name, fromMusicBrainz, item, allAlbums);
        return item;
    }

    /// <summary>
    /// Genres to consider adding: what MusicBrainz's community tags the artist with (cleaned up by your
    /// genre settings and mapping, spelled as in your library), then genres most artists with similar
    /// genres in your library also have. Nothing the artist already has.
    /// </summary>
    private List<GenreSuggestion> Suggest(string artist, List<string> fromMusicBrainz, GenreReviewItem item, List<MusicAlbum> allAlbums)
    {
        var have = item.Genres.Concat(item.PageGenres).Concat(item.AlbumGenres.Select(g => g.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var spelling = Spelling(allAlbums);
        var result = new List<GenreSuggestion>();
        void Add(string genre, string why)
        {
            var g = spelling.GetValueOrDefault(genre) ?? genre;
            if (g.Length > 0 && !have.Contains(g) && !result.Any(r => string.Equals(r.Name, g, StringComparison.OrdinalIgnoreCase)))
            {
                result.Add(new GenreSuggestion { Name = g, Why = why });
            }
        }

        // MusicBrainz, most-voted first.
        foreach (var g in Map().Apply(fromMusicBrainz.Take(8).ToList()))
        {
            Add(g, "MusicBrainz");
        }

        // Similar artists in your library: those sharing at least half of this artist's more specific
        // genres (the library's six broadest, such as Rock or Metal, don't count as similarity), and
        // what at least three of them, and one in eight, also have.
        if (have.Count > 0)
        {
            var sets = allAlbums.Where(a => a.AlbumArtists.Count > 0)
                .GroupBy(a => a.AlbumArtists[0], StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.SelectMany(a => a.Genres).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
            var broad = sets.Values.SelectMany(x => x).GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count()).Take(6).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var specific = have.Where(g => !broad.Contains(g)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (specific.Count == 0)
            {
                specific = have;
            }

            var need = Math.Max(1, (Math.Min(specific.Count, 4) + 1) / 2);
            var others = sets.Where(kv => !string.Equals(kv.Key, artist, StringComparison.OrdinalIgnoreCase) && kv.Value.Count(specific.Contains) >= need)
                .Select(kv => kv.Value).ToList();
            foreach (var (genre, count) in others.SelectMany(x => x).Where(g => !have.Contains(g))
                .GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.Key, g.Count()))
                .Where(x => x.Item2 >= 3 && x.Item2 * 8 >= others.Count)
                .OrderByDescending(x => x.Item2).Take(6))
            {
                Add(genre, $"{count} of {others.Count} similar artists");
            }
        }

        return result.Take(14).ToList();
    }

    private static GenreReviewItem Choice(string artist, GenreReviewItem? review, List<string> genres) => new()
    {
        Artist = artist,
        Genres = [.. genres],
        From = genres.Count > 0 ? "Your choice" : "None",
        Overridden = genres.Count > 0,
        TotalAlbums = review?.TotalAlbums ?? 0,
        AlbumGenres = review?.AlbumGenres ?? [],
        PageGenres = review?.PageGenres ?? [],
    };

    /// <summary>Chooses the genres for every album and song of one album artist (empty clears the choice).</summary>
    [HttpPost("GenreChoice")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult ChooseGenres([FromBody] GenreChoiceRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Artist))
        {
            return BadRequest("Artist is required.");
        }

        var genres = request.Genres.Select(g => g.Trim()).Where(g => g.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var plugin = Plugin.Instance!;
        plugin.Configuration.GenreOverrides.RemoveAll(o => string.Equals(o.Artist, request.Artist, StringComparison.OrdinalIgnoreCase));
        if (genres.Count > 0)
        {
            plugin.Configuration.GenreOverrides.Add(new GenreOverride { Artist = request.Artist, Genres = genres });
        }

        plugin.SaveConfiguration();
        return NoContent();
    }

    /// <summary>Starts a run in the background. Poll <c>Status</c> for progress.</summary>
    [HttpPost("Run")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult<RunStatus> Run([FromBody] RunRequest request)
    {
        if (!Enum.TryParse<RunScope>(request.Scope, ignoreCase: true, out var scope))
        {
            return BadRequest("Scope must be AlbumArtists, Genres or Automatic.");
        }

        RunFilter? only = request.RulesOnly ? new RunFilter(null, null, null, true) : null;
        if (!string.IsNullOrEmpty(request.From) && !string.IsNullOrEmpty(request.To))
        {
            only = new RunFilter(request.From, request.To, null);
            scope = RunScope.AlbumArtists;
        }
        else if (!string.IsNullOrEmpty(request.Artist))
        {
            only = new RunFilter(null, null, request.Artist);
            scope = RunScope.Genres;
        }

        else if (scope == RunScope.Genres && request.Apply && !string.IsNullOrEmpty(request.Show))
        {
            // Apply on a Genres sub-tab covers just the artists in it (and the search), so batches stay targeted.
            var artists = Genres(1, AllRows, request.Search, request.Show).Value!.Items.Select(i => i.Artist)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (artists.Count == 0)
            {
                return BadRequest("Nothing in this list to apply.");
            }

            only = new RunFilter(null, null, null, Artists: artists);
        }

        if (!_unifier.StartInBackground(scope, request.Apply, only))
        {
            return Conflict(_unifier.Status);
        }

        return Accepted(_unifier.Status);
    }

    /// <summary>The Write tags tab's state: whether it is on, the tag library, and what is running, waiting and just finished.</summary>
    [HttpGet("Tags/Status")]
    public ActionResult<object> TagStatus() => new
    {
        Enabled = Config.TagWritingEnabled,
        Library = FileTagger.LibraryVersion(),
        MaxAlbums = FileTagger.MaxAlbumsPerBatch,
        Config.TagBackupDays,
        Jobs = _tagger.Jobs(),
    };

    /// <summary>What TaggerFin did, newest first.</summary>
    [HttpGet("Log")]
    public ActionResult<List<LogEntry>> Log([FromServices] ActionLog log, [FromQuery] int limit = 50) =>
        log.Latest(Math.Clamp(limit, 1, ActionLog.Kept));

    /// <summary>Takes a waiting job out of the queue, or stops a scan. A write that started is never cut short.</summary>
    [HttpPost("Tags/Cancel")]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult CancelTagJob([FromQuery] string id) =>
        _tagger.Cancel(id) ? NoContent() : Conflict("That job already finished, or can't be stopped.");

    /// <summary>Turns the Write tags tab on or off.</summary>
    [HttpPost("Tags/Enable")]
    public ActionResult EnableTags([FromQuery] bool enabled, [FromQuery] int? backupDays)
    {
        var plugin = Plugin.Instance!;
        plugin.Configuration.TagWritingEnabled = enabled;
        if (backupDays is > 0)
        {
            plugin.Configuration.TagBackupDays = backupDays.Value;
        }

        plugin.SaveConfiguration();
        return NoContent();
    }

    /// <summary>Albums for the picker. <paramref name="show"/>: "new" (not written by this process yet) or "written".</summary>
    [HttpGet("Tags/Albums")]
    public ActionResult<ReviewPage<TagAlbum>> TagAlbums(string process, int page = 1, int pageSize = 50, string? search = null, string show = "new", bool scanPage = true, string? filter = null)
    {
        if (TagFilter.Parse(filter) is not { } wanted)
        {
            return BadRequest("The filter is not valid.");
        }

        var first = BuildTagAlbums(process, page, pageSize, search, show, wanted);
        var unscanned = first.Items.Where(a => a.Differ is null).Select(a => a.Id).ToList();
        if (!scanPage || unscanned.Count == 0 || show is "needs" or "insync" or "unscanned")
        {
            return first;
        }

        // Read just this page's files, so browsing works without a full scan.
        _tagger.ScanSome(unscanned);
        return BuildTagAlbums(process, first.Page, pageSize, search, show, wanted);
    }

    /// <summary>What the filter menu can narrow the picker by, with album counts, for a search and view.</summary>
    [HttpGet("Tags/FilterOptions")]
    public ActionResult<TagFilterOptions> TagFilters(string process, string? search = null, string show = "new")
    {
        var albums = TagAlbumItems(process).Where(a => InView(a, search, show)).ToList();
        static List<FilterOption> Count(IEnumerable<string> values) => values.Where(v => v.Length > 0)
            .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Select(g => new FilterOption { Value = g.First(), Albums = g.Count() })
            .OrderByDescending(o => o.Albums).ThenBy(o => o.Value, StringComparer.OrdinalIgnoreCase).ToList();
        return new TagFilterOptions
        {
            Artists = Count(albums.Select(a => a.AlbumArtist)).OrderBy(o => o.Value, StringComparer.OrdinalIgnoreCase).ToList(),
            Genres = Count(albums.SelectMany(a => a.Genres.Distinct(StringComparer.OrdinalIgnoreCase))),
            Decades = Count(albums.Select(a => a.Decade.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                .OrderByDescending(o => o.Value, StringComparer.Ordinal).ToList(),
            Fields = Count(albums.SelectMany(a => a.DifferIn)),
            Nfo = Count(albums.Select(a => a.Nfo ?? string.Empty)),
        };
    }

    private static bool InView(TagAlbum a, string? search, string show) =>
        (Matches(search, a.Name) || Matches(search, a.AlbumArtist)) && show switch
        {
            "written" => a.Written is not null,
            "unify" => a.NeedsUnify is { Count: > 0 },
            "needs" => a.Written is null && a.Differ > 0,
            "insync" => a.Differ == 0,
            "unscanned" => a.Written is null && a.Differ is null,
            _ => a.Written is null,
        };

    private ReviewPage<TagAlbum> BuildTagAlbums(string process, int page, int pageSize, string? search, string show, TagFilter filter)
    {
        var file = new ReviewFile<TagAlbum> { Items = TagAlbumItems(process) };
        var result = Page(file, page, pageSize is 10 or 20 or 50 or 100 ? pageSize : 50, _ => false,
            a => InView(a, search, show) && filter.Matches(a));
        result.Generated = null;
        return result;
    }

    private List<TagAlbum> TagAlbumItems(string process)
    {
        var written = Config.WrittenAlbums.Where(w => w.Process == process)
            .GroupBy(w => w.AlbumId).ToDictionary(g => g.Key, g => g.Max(w => w.Written));
        var scans = _tagger.ScanResults();
        var unify = UnifyNeeds.Load();
        var processFields = TagFields.ByProcess.GetValueOrDefault(process) ?? [];
        return _tagger.Albums()
            .Select(a =>
            {
                var s = scans.GetValueOrDefault(a.Id);
                return new TagAlbum
                {
                    Id = a.Id, Name = a.Name, AlbumArtist = a.AlbumArtists.FirstOrDefault() ?? string.Empty, Year = a.ProductionYear,
                    Written = written.TryGetValue(a.Id, out var w) ? w : null,
                    NeedsUnify = unify.Checked is null ? null : unify.Albums.GetValueOrDefault(a.Id) ?? [],
                    Differ = s is { FilesScanned: true } ? s.Differing(process) : null, Files = s?.Files ?? 0, Nfo = s?.Nfo,
                    Scanned = s is { FilesScanned: true } ? s.Scanned : null, Genres = a.Genres,
                    DifferIn = s is not { FilesScanned: true } ? [] : processFields.Where(f => s.ByField.GetValueOrDefault(f) > 0).ToList(),
                    DifferFields = s is not { FilesScanned: true } ? string.Empty : string.Join(", ", processFields
                        .Where(f => s.ByField.GetValueOrDefault(f) > 0).Select(f => $"{f} {s.ByField[f]}")),
                };
            })
            .OrderBy(a => a.AlbumArtist, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Year).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Album artist names Jellyfin keeps apart although they look like one artist.</summary>
    [HttpGet("LookAlikes")]
    public ActionResult<List<LookAlikeGroup>> LookAlikesList()
    {
        var names = _tagger.Albums().SelectMany(a => a.AlbumArtists.Distinct(StringComparer.Ordinal))
            .GroupBy(n => n, StringComparer.Ordinal)
            .Select(g => (g.Key, g.Count()));
        return LookAlikes.Find(names);
    }

    /// <summary>
    /// Merges look-alikes: a manual rule per other spelling (so later runs and new albums follow it),
    /// un-skips those renames, and applies just them now (journalled, so Undo works).
    /// </summary>
    [HttpPost("LookAlikes/Merge")]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult<RunStatus> Merge([FromBody] MergeRequest request)
    {
        var others = request.Others.Where(o => !string.IsNullOrWhiteSpace(o) && o != request.Keep).Distinct(StringComparer.Ordinal).ToList();
        if (string.IsNullOrWhiteSpace(request.Keep) || others.Count == 0)
        {
            return BadRequest("Name the spelling to keep and at least one other.");
        }

        if (_unifier.Status.Running)
        {
            return Conflict("A run is going. Merge again when it finishes.");
        }

        var plugin = Plugin.Instance!;
        var cfg = plugin.Configuration;
        try
        {
            foreach (var o in others)
            {
                // Replaces any rule that already catches this spelling.
                cfg.ManualAliases = RuleText.Upsert(cfg.ManualAliases, o, request.Keep, null);

                cfg.SkippedAlbumArtistRenames.RemoveAll(r => r.From == o);
            }
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }

        plugin.SaveConfiguration();
        var only = new RunFilter(null, request.Keep, null, Froms: others.ToHashSet(StringComparer.Ordinal));
        return _unifier.StartInBackground(RunScope.AlbumArtists, true, only)
            ? Accepted(_unifier.Status)
            : Conflict("A run is going. The rules are saved; merge again when it finishes.");
    }

    /// <summary>Starts a read-only scan of every file's tags against Jellyfin and album.nfo.</summary>
    [HttpPost("Tags/Scan")]
    public ActionResult ScanTags()
    {
        _tagger.StartScan(_unifier.CheckAsync);
        return Accepted();
    }

    /// <summary>Totals from the last scan, for the summary line.</summary>
    [HttpGet("Tags/ScanSummary")]
    public ActionResult<object> ScanSummary()
    {
        var all = _tagger.ScanResults();
        var unify = UnifyNeeds.Load();
        var scans = all.Where(kv => kv.Value.FilesScanned).ToDictionary(kv => kv.Key, kv => kv.Value);
        var written = Config.WrittenAlbums.Select(w => (w.AlbumId, w.Process)).ToHashSet();
        return new
        {
            Albums = scans.Count,
            Last = scans.Count == 0 ? (DateTime?)null : scans.Values.Max(s => s.Scanned),
            NeedNamesGenres = scans.Count(kv => kv.Value.NamesGenres > 0 && !written.Contains((kv.Key, TagFields.ProcessNamesGenres))),
            NeedOther = scans.Count(kv => kv.Value.Differing(TagFields.ProcessOther) > 0 && !written.Contains((kv.Key, TagFields.ProcessOther))),
            UnifyChecked = unify.Checked,
            NeedUnify = unify.Albums.Count,
            UnifyAlbumArtists = unify.Albums.Values.Count(f => f.Contains(UnifyNeeds.AlbumArtists)),
            UnifyGenres = unify.Albums.Values.Count(f => f.Contains(UnifyNeeds.Genres)),
            NfoDiffers = all.Count(kv => kv.Value.Nfo == "differs"),
            NfoNone = all.Count(kv => kv.Value.Nfo == "none"),
            ByField = TagFields.ByProcess.Values.SelectMany(f => f)
                .ToDictionary(f => f, f => scans.Values.Count(s => s.ByField.GetValueOrDefault(f) > 0)),
        };
    }

    /// <summary>Lets an album be written again by this process.</summary>
    [HttpPost("Tags/Forget")]
    public ActionResult ForgetWritten([FromQuery] Guid albumId, [FromQuery] string process)
    {
        var plugin = Plugin.Instance!;
        plugin.Configuration.WrittenAlbums.RemoveAll(w => w.AlbumId == albumId && w.Process == process);
        plugin.SaveConfiguration();
        return NoContent();
    }

    /// <summary>What a batch would change in each file. Reads the files; changes nothing.</summary>
    [HttpPost("Tags/Preview")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<TagPreview> PreviewTags([FromBody] TagRequest request)
    {
        var fields = TagFields.Allowed(request.Process, request.Fields);
        if (fields.Length == 0)
        {
            return BadRequest("Pick a process and at least one field.");
        }

        return _tagger.Preview(request.Process, fields, request.AlbumIds, HttpContext.RequestAborted);
    }

    /// <summary>Writes a batch, in the background. Needs writing turned on and Confirm "WRITE".</summary>
    [HttpPost("Tags/Write")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult WriteTags([FromBody] TagRequest request)
    {
        var fields = TagFields.Allowed(request.Process, request.Fields);
        if (!Config.TagWritingEnabled)
        {
            return BadRequest("Writing tags is turned off.");
        }

        if (!string.Equals(request.Confirm, "WRITE", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("Confirm must be WRITE.");
        }

        if (fields.Length == 0 || request.AlbumIds.Count == 0 || request.AlbumIds.Count > FileTagger.MaxAlbumsPerBatch)
        {
            return BadRequest($"Pick a process, at least one field and 1 to {FileTagger.MaxAlbumsPerBatch} albums.");
        }

        _tagger.StartWrite(request.Process, fields, request.AlbumIds);
        return Accepted();
    }

    /// <summary>The tag batches still kept for Undo, newest first.</summary>
    [HttpGet("Tags/Batches")]
    public ActionResult<List<TagBatch>> TagBatches() => _tagger.Batches();

    /// <summary>Deletes one batch's backups (or every batch's, with no batch) to free space. No Undo after that.</summary>
    [HttpPost("Tags/Purge")]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult<object> PurgeTags([FromQuery] string? batch = null) =>
        _tagger.Purge(string.IsNullOrEmpty(batch) ? null : batch) is { } message
            ? new { Message = message }
            : Conflict("A tag batch is going. Purge when it finishes.");

    /// <summary>Puts a batch's files back from its backups (only files nothing changed since).</summary>
    [HttpPost("Tags/Undo")]
    public ActionResult UndoTags([FromQuery] string batch)
    {
        _tagger.StartUndo(batch);
        return Accepted();
    }

    /// <summary>Space used by preview reports and undo records.</summary>
    [HttpGet("Storage")]
    public ActionResult<object> Storage() => TagUnifier.StorageUsage();

    /// <summary>Deletes preview reports (previews=true) and/or undo records older than runsOlderThanDays.</summary>
    [HttpPost("Storage/Purge")]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult<object> PurgeStorage([FromQuery] bool previews = false, [FromQuery] int? runsOlderThanDays = null) =>
        _unifier.PurgeJournals(previews, runsOlderThanDays) is { } message
            ? new { Message = message }
            : Conflict("A run is going. Try again when it finishes.");

    /// <summary>Whether a run is going, and how far along.</summary>
    [HttpGet("Status")]
    public ActionResult<RunStatus> Status() => _unifier.Status;

    private static bool Matches(string? search, string? text) =>
        string.IsNullOrWhiteSpace(search)
        || (text is not null && (text.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
            || NameNormalizer.Key(text).Contains(NameNormalizer.Key(search), StringComparison.Ordinal)));

    private static ReviewFile<T>? Read<T>(string path)
    {
        try
        {
            return System.IO.File.Exists(path)
                ? JsonSerializer.Deserialize<ReviewFile<T>>(System.IO.File.ReadAllText(path))
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private static bool Show(string show, bool skipped) => show switch
    {
        "skipped" => skipped,
        "active" => !skipped,
        _ => true,
    };

    private static ReviewPage<T> Page<T>(
        ReviewFile<T>? file, int page, int pageSize, Func<T, bool> isSkipped, Func<T, bool> matches)
    {
        if (pageSize != AllRows && !PageSizes.Contains(pageSize))
        {
            pageSize = 20;
        }

        var all = file?.Items ?? [];
        var filtered = all.Where(matches).ToList();
        var pages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)pageSize));
        page = Math.Clamp(page, 1, pages);
        return new ReviewPage<T>
        {
            Generated = file?.Generated,
            Applied = file?.Applied ?? false,
            Total = filtered.Count,
            TotalSkipped = all.Count(isSkipped),
            Page = page,
            PageSize = pageSize,
            Pages = pages,
            Items = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
        };
    }
}

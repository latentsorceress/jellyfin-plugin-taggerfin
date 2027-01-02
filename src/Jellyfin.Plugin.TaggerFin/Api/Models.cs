using System.Text.Json;
using Jellyfin.Plugin.TaggerFin.Tagging;
using Jellyfin.Plugin.TaggerFin.Unify;

namespace Jellyfin.Plugin.TaggerFin.Api;

/// <summary>Ignores every row of a review list that matches its search and filter, or restores ignored ones.</summary>
public sealed class SkipAllRequest
{
    /// <summary>"AlbumArtist" or "Genre".</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>True ignores them all; false restores them.</summary>
    public bool Skipped { get; set; }

    public string? Search { get; set; }

    public string Show { get; set; } = "all";
}

/// <summary>Request to ignore or restore one row of a review list.</summary>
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

/// <summary>Merge look-alike album artist names into one.</summary>
public sealed class MergeRequest
{
    /// <summary>The spelling to keep.</summary>
    public string Keep { get; set; } = string.Empty;

    /// <summary>The spellings to turn into it.</summary>
    public List<string> Others { get; set; } = [];
}

/// <summary>Request to add or change a manual rule.</summary>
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

/// <summary>A batch for Write tags.</summary>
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

    /// <summary>Groups (by property name) where every value is wanted except the ones listed.</summary>
    public List<string> Except { get; set; } = [];

    public bool Matches(TagAlbum a) =>
        Passes(nameof(Artists), Artists.Count, Artists.Contains(a.AlbumArtist, StringComparer.OrdinalIgnoreCase))
        && Passes(nameof(Genres), Genres.Count, a.Genres.Any(g => Genres.Contains(g, StringComparer.OrdinalIgnoreCase)))
        && Passes(nameof(Decades), Decades.Count, Decades.Contains(a.Decade))
        && Passes(nameof(Fields), Fields.Count, a.DifferIn.Any(Fields.Contains))
        && Passes(nameof(Nfo), Nfo.Count, a.Nfo is not null && Nfo.Contains(a.Nfo));

    private bool Passes(string group, int listed, bool hasOne) => listed == 0 || hasOne != Except.Contains(group);

    /// <summary>Reads the menu's JSON; null when it is not valid.</summary>
    public static TagFilter? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new TagFilter();
        }

        try
        {
            return JsonSerializer.Deserialize<TagFilter>(json) is { Artists: not null, Genres: not null, Decades: not null, Fields: not null, Nfo: not null, Except: not null } filter
                ? filter
                : null;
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

    /// <summary>Genres: only the artists Unify › Genres shows with this list ("show") and search.</summary>
    public string? Show { get; set; }

    public string? Search { get; set; }
}

/// <summary>One change the user ignored.</summary>
public sealed class IgnoredItem
{
    /// <summary>"AlbumArtist" (a rename) or "Genre" (an artist's genres).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The old spelling, or the album artist whose genres are left alone.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The name a rename would have given; null for genres.</summary>
    public string? To { get; set; }
}

/// <summary>One page of a review list.</summary>
public sealed class ReviewPage<T>
{
    public DateTime? Generated { get; set; }

    public bool Applied { get; set; }

    public int Total { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }

    public int Pages { get; set; }

    public List<T> Items { get; set; } = [];
}

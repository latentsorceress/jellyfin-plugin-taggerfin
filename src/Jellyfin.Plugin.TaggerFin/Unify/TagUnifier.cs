using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.TaggerFin.MusicBrainz;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>One field of one item, before and after. Journals hold a list of these so a run can be undone.</summary>
public sealed class JournalEntry
{
    public Guid ItemId { get; set; }

    public string ItemName { get; set; } = string.Empty;

    public string Field { get; set; } = string.Empty;

    public string[] Before { get; set; } = [];

    public string[] After { get; set; } = [];
}

/// <summary>
/// Runs the unification: reads music items from Jellyfin's database, looks their artists up on
/// MusicBrainz, and gives every credit the artist's canonical name.
/// Changes Jellyfin's database and, if that setting is on, existing album.nfo files. Music files are never written here.
/// </summary>
public sealed class TagUnifier
{
    private const string FieldArtists = "Artists";
    private const string FieldAlbumArtists = "AlbumArtists";
    private const string FieldGenres = "Genres";

    private static readonly JsonSerializerOptions JournalJson = new() { WriteIndented = true };

    /// <summary>An NFO in another encoding is left alone, rather than saved with its accents lost.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    private static readonly char[] IdSeparators = ['/', ';', ','];

    private readonly ILibraryManager _libraryManager;
    private readonly MusicBrainzClient _musicBrainz;
    private readonly Discogs.DiscogsClient _discogs;
    private readonly Tagging.FileTagger _tagger;
    private readonly ActionLog _log;
    private readonly ILogger<TagUnifier> _logger;
    private readonly SemaphoreSlim _running = new(1, 1);
    private readonly object _statusLock = new();
    private readonly Tagging.TagQueue _queue;
    private RunStatus _status = new();

    public TagUnifier(ILibraryManager libraryManager, MusicBrainzClient musicBrainz, Discogs.DiscogsClient discogs, Tagging.FileTagger tagger, ActionLog log, ILogger<TagUnifier> logger)
    {
        _log = log;
        _libraryManager = libraryManager;
        _musicBrainz = musicBrainz;
        _discogs = discogs;
        _tagger = tagger;
        _logger = logger;
        // Its own gate: each job takes its turn at _running, so a scan's check can go between two jobs.
        _queue = new Tagging.TagQueue(new SemaphoreSlim(1, 1), log, logger);
    }

    private static string DataFolder => Plugin.Instance!.DataFolderPath;

    private static string JournalFolder => Path.Combine(DataFolder, "journal");

    private static string NfoBackupFolder => Path.Combine(DataFolder, "nfo-backups");

    internal static string AlbumArtistReviewPath => Path.Combine(DataFolder, "review-albumartists.json");

    internal static string GenreReviewPath => Path.Combine(DataFolder, "review-genres.json");

    /// <summary>A run is going, or some are waiting in the queue.</summary>
    public bool IsRunning => _running.CurrentCount == 0 || _queue.IsWorking;

    public RunStatus Status
    {
        get
        {
            lock (_statusLock)
            {
                return new RunStatus
                {
                    Running = _status.Running, Scope = _status.Scope, Apply = _status.Apply, Progress = _status.Progress,
                    Started = _status.Started, Finished = _status.Finished, Message = _status.Message,
                    FromQueue = _status.FromQueue,
                };
            }
        }
    }

    /// <summary>The automatic run: after a library scan, or from Scheduled Tasks. Follows the Dry run setting.</summary>
    public async Task RunAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (Status is { Running: true, Scope: nameof(RunScope.Automatic) })
        {
            _logger.LogInformation("TaggerFin is already doing an automatic run; skipping this one");
            return;
        }

        await RunAsync(RunScope.Automatic, null, null, progress, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Puts a preview or an apply at the end of the queue, limited to some rows of a review list when
    /// <paramref name="only"/> is given. A whole preview or apply that is still waiting is not added twice.
    /// </summary>
    public Tagging.TagJob Queue(RunScope scope, bool apply, RunFilter? only = null)
    {
        var kind = apply ? Tagging.TagQueue.Apply : Tagging.TagQueue.Preview;
        var title = Title(scope, only);
        return (only is null ? _queue.Jobs().FirstOrDefault(j => j.State == "Queued" && j.Kind == kind && j.Title == title) : null)
            ?? _queue.Add(new Tagging.TagJob
            {
                Kind = kind,
                Title = title,
                Work = job => RunAsync(scope, apply, only, new Progress<double>(p => job.Report(p, string.Empty)), job, apply ? CancellationToken.None : job.Stop.Token)
                    .GetAwaiter().GetResult(),
            });
    }

    /// <summary>Previews and applies: running, waiting and just finished.</summary>
    public List<Tagging.TagJob> Jobs() => _queue.Jobs();

    /// <summary>Takes a waiting preview or apply out, or stops a running preview.</summary>
    public bool Cancel(string id) => _queue.Cancel(id);

    /// <summary>
    /// Runs one scope, after waiting for any run that is going. <paramref name="apply"/> true changes the
    /// library and false only previews, whatever the Dry run setting says; null follows the setting.
    /// A run for a <paramref name="job"/> is logged by the queue.
    /// </summary>
    private async Task<string> RunAsync(RunScope scope, bool? apply, RunFilter? only, IProgress<double> progress, Tagging.TagJob? job, CancellationToken cancellationToken)
    {
        if (!_running.Wait(0, cancellationToken))
        {
            job?.Report(0, "Waiting for another run to finish.");
            await _running.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        var dryRun = scope == RunScope.Check || (apply.HasValue ? !apply.Value : Plugin.Instance!.Configuration.DryRun);
        lock (_statusLock)
        {
            _status = new RunStatus { Running = true, Scope = scope.ToString(), Apply = !dryRun, Started = DateTime.Now, FromQueue = job is not null };
        }

        var tracked = new Progress<double>(p =>
        {
            lock (_statusLock)
            {
                _status.Progress = p;
            }

            progress.Report(p);
        });

        var state = "Done";
        var message = string.Empty;
        try
        {
            message = await RunCoreAsync(scope, dryRun, only, tracked, cancellationToken).ConfigureAwait(false);
            return message;
        }
        catch (OperationCanceledException)
        {
            message = "Cancelled.";
            state = "Cancelled";
            throw;
        }
        catch (Exception ex)
        {
            message = "Failed: " + ex.Message;
            state = "Failed";
            _logger.LogError(ex, "TaggerFin run failed");
            throw;
        }
        finally
        {
            lock (_statusLock)
            {
                _status.Running = false;
                _status.Finished = DateTime.Now;
                _status.Message = message;
                _status.Progress = 100;
                if (scope != RunScope.Check && job is null)
                {
                    // A scan and a queued job are logged by their queue.
                    Log(dryRun ? "Preview" : "Apply", Title(scope, only), message, _status.Started ?? DateTime.Now, state);
                }
            }

            _running.Release();
        }
    }

    /// <summary>
    /// Finds which albums need unify, for a scan. Changes nothing, whatever the settings say. Waits for
    /// a run that is already going. With <paramref name="albums"/>, looks at just those.
    /// </summary>
    public async Task<string> CheckAsync(IReadOnlySet<Guid>? albums, Action<double> progress, CancellationToken cancellationToken)
    {
        var only = albums is null ? null : new RunFilter(null, null, null, Albums: albums);
        await RunAsync(RunScope.Check, false, only, new Progress<double>(progress), null, cancellationToken).ConfigureAwait(false);
        return UnifyNeeds.Load().Describe(albums);
    }

    private static string Title(RunScope scope, RunFilter? only)
    {
        var what = scope switch
        {
            RunScope.AlbumArtists => "Album artists",
            RunScope.Genres => "Genres",
            RunScope.NfoFiles => "album.nfo files",
            _ => "Automatic run",
        };
        return only switch
        {
            { From: { } from } => $"{what}: {from} → {only.To}",
            { Froms: { Count: > 0 } froms } => $"{what}: {Tagging.FileTagger.Shorten([.. froms])} → {only.To}",
            { Artist: { } artist } => $"{what}: {artist}",
            { Artists: { Count: > 0 } artists } => $"{what}: {Tagging.FileTagger.Shorten([.. artists])}",
            _ => what,
        };
    }

    private void Log(string kind, string title, string message, DateTime started, string state = "Done") =>
        _log.Add(new LogEntry { Started = started, Finished = DateTime.Now, Kind = kind, Title = title, State = state, Message = message });

    private async Task<string> RunCoreAsync(RunScope scope, bool dryRun, RunFilter? only, IProgress<double> progress, CancellationToken cancellationToken)
    {
        only ??= new RunFilter(null, null, null);
        var single = only.Limited;
        if (scope == RunScope.NfoFiles)
        {
            return await SyncNfoFilesAsync(dryRun, progress, cancellationToken).ConfigureAwait(false);
        }

        var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin not loaded");
        var cfg = plugin.Configuration;
        var started = DateTime.Now;
        var startedUtc = DateTime.UtcNow;
        var doAlbumArtists = scope != RunScope.Genres;
        // Automatic runs always work genres out, so genre choices reach new albums; they only set
        // artist-page genres when "Artist page genres in automatic runs" is on.
        var doGenres = scope != RunScope.AlbumArtists;
        var skippedRenames = new HashSet<(string, string)>(
            cfg.SkippedAlbumArtistRenames.Select(r => (r.From, r.To)));
        var skippedGenreArtists = new HashSet<string>(cfg.SkippedGenreArtists, StringComparer.OrdinalIgnoreCase);
        _logger.LogInformation(
            "TaggerFin starting: {Scope}, dry run {DryRun}; data folder {Folder}", scope, dryRun, DataFolder);

        var artistEntities = Query(BaseItemKind.MusicArtist).OfType<MusicArtist>().ToList();
        var albums = Query(BaseItemKind.MusicAlbum).OfType<MusicAlbum>().ToList();
        // Checking a few albums still needs every album's artist, to know the spellings in use, but
        // only their own songs.
        var tracks = only.Albums is null
            ? Query(BaseItemKind.Audio).OfType<Audio>().ToList()
            : only.Albums.SelectMany(id => Query(BaseItemKind.Audio, id)).OfType<Audio>().ToList();
        bool Looked(MusicAlbum album) => only.Albums?.Contains(album.Id) != false;
        progress.Report(2);

        // 1. Album artists' MusicBrainz IDs, and the spellings the library pairs them with.
        //    Only album-artist credits and the artist pages of album artists count: track-artist
        //    tags pair names with the wrong IDs too often ("Jean" with Bach's ID).
        var albumArtistKeys = new HashSet<string>(
            albums.SelectMany(a => a.AlbumArtists).Concat(tracks.SelectMany(t => t.AlbumArtists)).Select(NameNormalizer.Key),
            StringComparer.Ordinal);
        var pairs = new List<(string Name, string Mbid)>();
        foreach (var artist in artistEntities)
        {
            if (albumArtistKeys.Contains(NameNormalizer.Key(artist.Name))
                && SingleId(artist, MetadataProvider.MusicBrainzArtist) is { } id)
            {
                pairs.Add((artist.Name, id));
            }
        }

        foreach (var album in albums)
        {
            if (album.AlbumArtists.Count == 1 && SingleId(album, MetadataProvider.MusicBrainzAlbumArtist) is { } id)
            {
                pairs.Add((album.AlbumArtists[0], id));
            }
        }

        foreach (var track in tracks)
        {
            if (track.AlbumArtists.Count == 1 && SingleId(track, MetadataProvider.MusicBrainzAlbumArtist) is { } aa)
            {
                pairs.Add((track.AlbumArtists[0], aa));
            }
        }

        var ownIds = only.Albums is null
            ? null
            : albums.Where(Looked).Select(a => SingleId(a, MetadataProvider.MusicBrainzAlbumArtist))
                .Concat(tracks.Select(t => SingleId(t, MetadataProvider.MusicBrainzAlbumArtist)))
                .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var mbids = pairs.Select(p => p.Mbid).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _logger.LogInformation(
            "TaggerFin: {Artists} artists, {Albums} albums, {Tracks} tracks, {Ids} MusicBrainz artist IDs",
            artistEntities.Count, albums.Count, tracks.Count, mbids.Count);

        // 2. Canonical names from MusicBrainz. Merged artists answer with their new ID; key by that.
        var useDiscogs = string.Equals(cfg.NameSource, "Discogs", StringComparison.OrdinalIgnoreCase);
        var discogsOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var currentId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var canonical = new Dictionary<string, CanonicalArtist>(StringComparer.OrdinalIgnoreCase);
        var unreachable = new List<string>();
        var notFound = new List<string>();
        for (var i = 0; i < mbids.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var mbid = mbids[i];
            if (ownIds?.Contains(mbid) == false && _musicBrainz.GetCached(mbid) is null)
            {
                continue; // another album's artist: not worth a request when only a few albums are checked
            }

            var rec = ownIds?.Contains(mbid) == false ? _musicBrainz.GetCached(mbid) : await _musicBrainz.GetArtistAsync(
                mbid, cfg.MusicBrainzBaseUrl, cfg.MusicBrainzRequestDelayMs, cfg.CacheDays, cancellationToken, useDiscogs).ConfigureAwait(false);
            if (rec is null)
            {
                unreachable.Add(mbid);
            }
            else if (rec.NotFound || string.IsNullOrWhiteSpace(rec.Name))
            {
                notFound.Add(mbid);
            }
            else
            {
                var id = string.IsNullOrEmpty(rec.CurrentMbid) ? mbid : rec.CurrentMbid;
                currentId[mbid] = id;
                var name = cfg.PreferLatinNames && !MusicBrainzClient.HasLatinLetters(rec.Name) && rec.LatinName is { } latin
                    ? latin
                    : rec.Name;
                var aliases = rec.Aliases.Append(rec.Name).ToList();
                if (rec.DiscogsId is not null)
                {
                    discogsOf.TryAdd(id, rec.DiscogsId);
                }

                if (canonical.TryGetValue(id, out var existing))
                {
                    canonical[id] = existing with { Aliases = existing.Aliases.Union(aliases).ToList() };
                }
                else
                {
                    canonical[id] = new CanonicalArtist(id, name, aliases);
                }
            }

            progress.Report(2 + (68.0 * (i + 1) / Math.Max(mbids.Count, 1)));
        }

        _musicBrainz.SaveCache();

        // Names from Discogs, if that is the chosen source: MusicBrainz still says who each artist is
        // (IDs and aliases); Discogs gives the name shown. Found through the Discogs page MusicBrainz
        // links to, or by searching the name when a Discogs token is set. Artists Discogs doesn't know
        // keep their MusicBrainz name.
        if (useDiscogs)
        {
            var ids = canonical.Keys.ToList();
            int fromDiscogs = 0, n = 0;
            foreach (var id in ids.Where(id => ownIds is null || ownIds.Contains(id)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress.Report(70 + (5.0 * n++ / Math.Max(ids.Count, 1)));
                var artist = canonical[id];
                var discogsId = discogsOf.GetValueOrDefault(id);
                if (discogsId is null && !string.IsNullOrWhiteSpace(cfg.DiscogsToken))
                {
                    discogsId = await _discogs.SearchAsync(artist.Name, cfg.DiscogsToken, cfg.DiscogsRequestDelayMs, cancellationToken).ConfigureAwait(false);
                }

                if (discogsId is null)
                {
                    continue;
                }

                var d = await _discogs.GetArtistAsync(discogsId, cfg.DiscogsToken, cfg.DiscogsRequestDelayMs, cfg.CacheDays, cancellationToken).ConfigureAwait(false);
                if (d is { NotFound: false, Name: { Length: > 0 } discogsName } && discogsName != artist.Name)
                {
                    canonical[id] = artist with { Name = discogsName, Aliases = artist.Aliases.Append(artist.Name).Append(discogsName).Distinct().ToList() };
                    fromDiscogs++;
                }
            }

            _discogs.SaveCache();
            _logger.LogInformation("TaggerFin: {Count} artist names taken from Discogs", fromDiscogs);
        }

        var resolver = new ArtistResolver(
            canonical.Values,
            pairs.Where(p => currentId.ContainsKey(p.Mbid)).Select(p => (p.Name, currentId[p.Mbid])),
            ArtistResolver.ParseManualRules(cfg.ManualAliases),
            cfg.UseMusicBrainzAliases);

        string? Translate(string? mbid) => mbid is not null && currentId.TryGetValue(mbid, out var c) ? c : null;

        // 3. Work out the changes.
        var genreByArtist = BuildGenreLookup(artistEntities, currentId);
        var renames = new Dictionary<(string From, string To), (int Count, ResolveSource Source)>();
        var plan = new List<(BaseItem Item, JournalEntry Entry)>();
        var unknownsSkipped = 0;
        var genreReview = new Dictionary<string, GenreReviewItem>(StringComparer.OrdinalIgnoreCase);
        var genreCounts = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        var genreOverrides = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in cfg.GenreOverrides.Where(o => o.Genres.Count > 0))
        {
            genreOverrides[o.Artist] = [.. o.Genres];
        }

        IReadOnlyList<string> Rewrite(IReadOnlyList<string> names, string? singleMbid)
        {
            var mbid = names.Count == 1 ? Translate(singleMbid) : null;
            var result = new List<string>(names.Count);
            foreach (var name in names)
            {
                var r = resolver.Resolve(name, mbid);
                var newName = r.Canonical ?? name;
                if (!string.Equals(newName, name, StringComparison.Ordinal))
                {
                    if (cfg.SkipUnknown && (Placeholders.IsArtist(name) || Placeholders.IsArtist(newName)))
                    {
                        unknownsSkipped++;
                        newName = name;
                    }
                    else
                    {
                        // Listed for review even when skipped, so the skip can be undone on the page.
                        var key = (name, newName);
                        renames[key] = renames.TryGetValue(key, out var v) ? (v.Count + 1, v.Source) : (1, r.Source);
                        if (skippedRenames.Contains(key) || !only.AllowsRename(name, newName, r.Source == ResolveSource.Manual))
                        {
                            newName = name;
                        }
                    }
                }

                if (!result.Contains(newName, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(newName);
                }
            }

            return result;
        }

        void Plan(BaseItem item, string field, IReadOnlyList<string> before, IReadOnlyList<string> after)
        {
            // A run only ever writes album artists and genres. The Artist field (the song's own
            // performers, "feat." and all) belongs to the tags and is never changed; only Undo of an
            // old journal may write it back.
            if (field == FieldArtists)
            {
                throw new InvalidOperationException("TaggerFin never changes the Artist field.");
            }

            if (!before.SequenceEqual(after, StringComparer.Ordinal))
            {
                plan.Add((item, new JournalEntry
                {
                    ItemId = item.Id,
                    ItemName = item is Audio a ? $"{a.AlbumArtists.FirstOrDefault()} - {a.Album} - {a.Name}" : item.Name,
                    Field = field,
                    Before = [.. before],
                    After = [.. after],
                }));
            }
        }

        var genreMap = new GenreMap(cfg.GenreMapText, cfg.CapitaliseGenres, cfg.SplitJoinedGenres, cfg.FixNumberGenres);

        // An album's (or song's) new genres come from, in order: your genre rule for the artist;
        // the artist page, if "Use the artist page's genres" is on; else its own genres. Either way
        // the genre mapping (renames, capitalising, additions) is applied on top.
        void PlanGenres(BaseItem item, IReadOnlyList<string> albumArtists, bool isAlbum)
        {
            if (!doGenres || albumArtists.Count == 0)
            {
                return;
            }

            var artist = albumArtists[0];
            if (!genreReview.TryGetValue(artist, out var review))
            {
                var page = GenresFor(albumArtists, genreByArtist, resolver) ?? [];
                review = new GenreReviewItem { Artist = artist, PageGenres = page };
                if (genreOverrides.TryGetValue(artist, out var chosen))
                {
                    // Your choice is final: the mapping already offered its genres in the chooser.
                    (review.Genres, review.From, review.Overridden) = (chosen, "Your choice", true);
                }
                else if (cfg.UseArtistPageGenres && page.Length > 0)
                {
                    (review.Genres, review.From) = (genreMap.Apply(page), "Artist page");
                }
                else
                {
                    review.From = genreMap.IsEmpty ? "None" : "Their own, mapped";
                }

                genreReview[artist] = review;
                genreCounts[artist] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            }

            if (isAlbum)
            {
                review.TotalAlbums++;
                foreach (var genre in item.Genres.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    genreCounts[artist][genre] = genreCounts[artist].GetValueOrDefault(genre) + 1;
                }
            }

            var fromPage = !review.Overridden && review.Genres.Length > 0;
            var g = review.Genres.Length > 0 ? review.Genres : genreMap.Apply(item.Genres);
            if (g.Length == 0 || item.Genres.SequenceEqual(g, StringComparer.Ordinal))
            {
                return;
            }

            // Your own choice is never second-guessed as "unknown".
            if (fromPage && cfg.SkipUnknown && Placeholders.AreAllGenres(g))
            {
                unknownsSkipped++;
                return;
            }

            if (isAlbum)
            {
                review.Albums++;
            }
            else
            {
                review.Songs++;
            }

            // Artist-page genres reach automatic runs only with "Include artist page genres in
            // automatic runs"; your rules and the mapping always do.
            var allowed = !fromPage || scope is RunScope.Genres or RunScope.Check || cfg.OverrideAlbumGenresFromArtist;
            if (allowed && !skippedGenreArtists.Contains(artist) && only.AllowsGenres(artist, fromPage))
            {
                Plan(item, FieldGenres, item.Genres, g);
            }
        }

        // Album artists only: track artists ("feat." credits and the like) are never touched.
        var albumArtistsByAlbum = new Dictionary<Guid, IReadOnlyList<string>>();
        foreach (var album in albums.Where(Looked))
        {
            var newAlbumArtists = Rewrite(album.AlbumArtists, SingleId(album, MetadataProvider.MusicBrainzAlbumArtist));
            albumArtistsByAlbum[album.Id] = newAlbumArtists;
            if (doAlbumArtists)
            {
                Plan(album, FieldAlbumArtists, album.AlbumArtists, newAlbumArtists);
            }

            PlanGenres(album, newAlbumArtists, isAlbum: true);
        }

        var songsAligned = 0;
        for (var i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i];
            var own = Rewrite(track.AlbumArtists, SingleId(track, MetadataProvider.MusicBrainzAlbumArtist));
            var newAlbumArtists = own;
            if (cfg.SongsFollowAlbum
                && track.AlbumEntity is { } parentAlbum
                && albumArtistsByAlbum.TryGetValue(parentAlbum.Id, out var albumLevel)
                // Only a single album artist is copied down. An album Jellyfin lists under several
                // (a soundtrack, a split) keeps each song's own, or every song would get them all.
                && albumLevel.Count == 1)
            {
                if (!own.SequenceEqual(albumLevel, StringComparer.Ordinal))
                {
                    songsAligned++;
                }

                newAlbumArtists = albumLevel;
            }

            if (doAlbumArtists)
            {
                Plan(track, FieldAlbumArtists, track.AlbumArtists, newAlbumArtists);
            }

            PlanGenres(track, newAlbumArtists, isAlbum: false);

            if (i % 2000 == 0)
            {
                progress.Report(70 + (10.0 * i / Math.Max(tracks.Count, 1)));
            }
        }

        // 4. Apply: everything on a real run. On an automatic dry run, only albums (and their songs)
        //    Jellyfin added since the previous automatic run, if "Apply to new albums" is on.
        var cutoff = cfg.NewAlbumsSinceUtc;
        var newAlbumsOnly = dryRun && scope == RunScope.Automatic && cfg.ApplyToNewAlbums && cutoff is not null;
        var toApply = !dryRun ? plan : newAlbumsOnly ? plan.Where(p => IsNew(p.Item, cutoff!.Value)).ToList() : [];
        var newAlbums = newAlbumsOnly ? toApply.Select(p => p.Item).OfType<MusicAlbum>().Select(a => a.Id).Distinct().Count() : 0;

        Directory.CreateDirectory(JournalFolder);
        string JournalName(string kind, string what) => Path.Combine(
            JournalFolder,
            string.Format(CultureInfo.InvariantCulture, "{0}-{1:yyyyMMdd-HHmmssfff}-{2}.json", kind, started, what));
        var journalPath = JournalName(dryRun ? "dryrun" : "run", scope.ToString().ToLowerInvariant());
        // A real run's journal holds what it changed; a dry run's, what it would have.
        if (scope != RunScope.Check)
        {
            await File.WriteAllTextAsync(journalPath, JsonSerializer.Serialize((dryRun ? plan : toApply).Select(p => p.Entry), JournalJson), cancellationToken)
                .ConfigureAwait(false);
        }

        var appliedJournal = dryRun ? JournalName("run", "newalbums") : journalPath;
        if (newAlbumsOnly && toApply.Count > 0)
        {
            // Its own journal, so Undo can take back just what was applied to the new albums.
            await File.WriteAllTextAsync(
                appliedJournal, JsonSerializer.Serialize(toApply.Select(p => p.Entry), JournalJson), cancellationToken)
                .ConfigureAwait(false);
        }

        var applied = 0;
        var failedItems = new HashSet<Guid>();
        NfoResult? nfoResult = null;
        if (toApply.Count > 0)
        {
            foreach (var group in toApply.GroupBy(p => p.Item.Id))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = group.First().Item;
                foreach (var (_, entry) in group)
                {
                    SetField(item, entry.Field, entry.After);
                }

                try
                {
                    // MetadataImport: saved to the database, but below the level at which
                    // Jellyfin's metadata savers write NFO files next to the music.
                    await _libraryManager.UpdateItemAsync(item, item.GetParent(), ItemUpdateType.MetadataImport, cancellationToken)
                        .ConfigureAwait(false);
                    applied++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Not saved, so Jellyfin must not go on showing it as changed.
                    failedItems.Add(item.Id);
                    foreach (var (_, entry) in group)
                    {
                        SetField(item, entry.Field, entry.Before);
                    }

                    _logger.LogError(ex, "TaggerFin could not update {Item}", item.Name);
                }

                if (applied % 200 == 0)
                {
                    progress.Report(80 + (18.0 * applied / Math.Max(toApply.Count, 1)));
                }
            }

            toApply = toApply.Where(p => !failedItems.Contains(p.Item.Id)).ToList();
            if (cfg.WriteNfoFiles)
            {
                // Each changed album's album.nfo gets the fields this run changed on it.
                var nfo = toApply.Where(p => p.Item is MusicAlbum).GroupBy(p => p.Item.Id).Select(g =>
                {
                    var album = (MusicAlbum)g.First().Item;
                    var fields = g.Select(p => p.Entry.Field).ToHashSet(StringComparer.Ordinal);
                    return (album, (IReadOnlyList<string>?)(fields.Contains(FieldAlbumArtists) ? album.AlbumArtists : null),
                        (IReadOnlyList<string>?)(fields.Contains(FieldGenres) ? album.Genres : null));
                }).ToList();
                nfoResult = await WriteNfoAsync(nfo, BackupName(appliedJournal), false, cancellationToken).ConfigureAwait(false);
                _tagger.RefreshNfo(nfo.Select(n => n.album));
            }

            if (doAlbumArtists)
            {
                EnsureArtistEntities(
                    renames.Where(kv => !skippedRenames.Contains(kv.Key) && only.AllowsRename(kv.Key.From, kv.Key.To, kv.Value.Source == ResolveSource.Manual))
                        .Select(kv => kv.Key.To).Distinct(StringComparer.Ordinal),
                    canonical,
                    resolver);
            }
        }

        // 5. Review lists for the settings page, and the report.
        if (only.Albums is not null)
        {
            AddToReviews(renames, genreReview, genreCounts);
        }

        if (doAlbumArtists && only.Albums is null)
        {
            WriteReview(AlbumArtistReviewPath, new ReviewFile<AlbumArtistReviewItem>
            {
                Generated = started,
                Applied = !dryRun && !single,
                Items = renames
                    .OrderBy(r => r.Key.To, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Key.From, StringComparer.OrdinalIgnoreCase)
                    .Select(r => new AlbumArtistReviewItem
                    {
                        From = r.Key.From, To = r.Key.To, Source = r.Value.Source.ToString(), Credits = r.Value.Count,
                    })
                    .ToList(),
            });
        }

        if (doGenres && only.Albums is null)
        {
            foreach (var (artist, item) in genreReview)
            {
                item.AlbumGenres = genreCounts[artist]
                    .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(kv => new GenreCount { Name = kv.Key, Albums = kv.Value })
                    .ToList();
            }

            WriteReview(GenreReviewPath, new ReviewFile<GenreReviewItem>
            {
                Generated = started,
                Applied = !dryRun && !single,
                Items = genreReview.Values.OrderBy(g => g.Artist, StringComparer.OrdinalIgnoreCase).ToList(),
            });
        }

        // Which albums still need unify.
        static IEnumerable<(Guid, string)> ByAlbum(IEnumerable<(BaseItem Item, JournalEntry Entry)> changes) => changes
            .Select(c => (Album: c.Item is Audio song ? song.AlbumEntity?.Id ?? Guid.Empty : c.Item.Id, c.Entry.Field))
            .Where(c => c.Album != Guid.Empty);
        var needs = UnifyNeeds.Load();
        needs.Update(
            single && only.Albums is null ? [] : scope switch
            {
                RunScope.Check => [UnifyNeeds.AlbumArtists, UnifyNeeds.Genres],
                RunScope.Genres => [UnifyNeeds.Genres],
                _ => [UnifyNeeds.AlbumArtists], // an automatic run may leave artist-page genres out
            },
            ByAlbum(plan),
            ByAlbum(toApply),
            only.Albums);
        if (scope == RunScope.Check && only.Albums is null)
        {
            needs.Checked = started;
        }

        needs.Save();
        if (scope == RunScope.Check)
        {
            progress.Report(100);
            return $"Checked: {needs.Describe(only.Albums)}.";
        }

        var report = (nfoResult is { } nr ? nr.Describe() + Environment.NewLine : string.Empty) + BuildReport(
            newAlbumsOnly ? (newAlbums, toApply.Count) : null, scope, unknownsSkipped, skippedRenames, songsAligned, dryRun, started,
            artistEntities.Count, albums.Count, tracks.Count, mbids.Count, canonical.Count,
            unreachable, notFound, renames, plan.Count, applied, failedItems.Count, resolver, journalPath);
        await File.WriteAllTextAsync(Path.Combine(DataFolder, "last-run-report.txt"), report, cancellationToken).ConfigureAwait(false);
        plugin.Change(c =>
        {
            c.LastRunReport = Truncate(report, 200);
            if (scope == RunScope.Automatic)
            {
                // The first automatic run only sets the starting point: nothing counts as new yet.
                c.NewAlbumsSinceUtc = startedUtc;
            }
        });

        _logger.LogInformation(
            "TaggerFin finished: {Scope}, {Changes} field changes planned, {Applied} items updated, {Failed} failed (dry run: {DryRun})",
            scope, plan.Count, applied, failedItems.Count, dryRun);
        progress.Report(100);
        return dryRun
            ? $"Preview done: {plan.Count} changes would be made." + (newAlbumsOnly ? $" Applied {toApply.Count} to {newAlbums} new albums." : string.Empty)
            : $"Done: {toApply.Count} changes on {applied} items" + (failedItems.Count > 0 ? $", {failedItems.Count} failed." : ".");
    }

    /// <summary>
    /// Puts what a few new albums bring onto the two pages' lists. Rows already there stay as the last
    /// full run counted them.
    /// </summary>
    private static void AddToReviews(
        Dictionary<(string From, string To), (int Count, ResolveSource Source)> renames,
        Dictionary<string, GenreReviewItem> genreReview,
        Dictionary<string, Dictionary<string, int>> genreCounts)
    {
        if (SafeFile.ReadJson<ReviewFile<AlbumArtistReviewItem>>(AlbumArtistReviewPath) is { } names)
        {
            var added = renames.Where(r => !names.Items.Any(i => i.From == r.Key.From && i.To == r.Key.To))
                .Select(r => new AlbumArtistReviewItem { From = r.Key.From, To = r.Key.To, Source = r.Value.Source.ToString(), Credits = r.Value.Count })
                .ToList();
            if (added.Count > 0)
            {
                names.Items = names.Items.Concat(added)
                    .OrderBy(i => i.To, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.From, StringComparer.OrdinalIgnoreCase).ToList();
                names.Applied = false;
                WriteReview(AlbumArtistReviewPath, names);
            }
        }

        if (SafeFile.ReadJson<ReviewFile<GenreReviewItem>>(GenreReviewPath) is { } genres)
        {
            var rows = genres.Items.ToDictionary(i => i.Artist, StringComparer.OrdinalIgnoreCase);
            var changed = false;
            foreach (var (artist, item) in genreReview)
            {
                if (!rows.TryGetValue(artist, out var row))
                {
                    item.AlbumGenres = genreCounts[artist].OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(kv => new GenreCount { Name = kv.Key, Albums = kv.Value }).ToList();
                    rows[artist] = item;
                    changed = true;
                }
                else if (item.Albums + item.Songs > 0 && row.Albums + row.Songs == 0)
                {
                    // This artist had nothing to do until now.
                    (row.Albums, row.Songs, row.Genres, row.From) = (item.Albums, item.Songs, item.Genres, item.From);
                    changed = true;
                }
            }

            if (changed)
            {
                genres.Items = rows.Values.OrderBy(g => g.Artist, StringComparer.OrdinalIgnoreCase).ToList();
                genres.Applied = false;
                WriteReview(GenreReviewPath, genres);
            }
        }
    }

    private static void WriteReview<T>(string path, ReviewFile<T> review) => SafeFile.Write(path, JsonSerializer.Serialize(review));

    /// <summary>Restores the values recorded in the newest real-run journal, and switches back to dry run.</summary>
    public async Task<string> UndoLastRunAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        await _running.WaitAsync(cancellationToken).ConfigureAwait(false);
        var undoStarted = DateTime.Now;
        try
        {
            var plugin = Plugin.Instance!;
            var latest = Directory.Exists(JournalFolder)
                ? Directory.GetFiles(JournalFolder, "run-*.json")
                    .Where(f => !f.EndsWith(".undone.json", StringComparison.OrdinalIgnoreCase))
                    .OrderDescending(StringComparer.Ordinal)
                    .FirstOrDefault()
                : null;
            if (latest is null)
            {
                return "Nothing to undo: no real run has been journaled.";
            }

            // Stop the next library scan from re-applying what is being undone.
            plugin.Change(c => c.DryRun = true);

            var entries = JsonSerializer.Deserialize<List<JournalEntry>>(
                await File.ReadAllTextAsync(latest, cancellationToken).ConfigureAwait(false)) ?? [];
            int restored = 0, skipped = 0, i = 0;
            foreach (var group in entries.GroupBy(e => e.ItemId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress.Report(100.0 * i++ / Math.Max(entries.Count, 1));
                var item = _libraryManager.GetItemById(group.Key);
                if (item is null)
                {
                    skipped += group.Count();
                    continue;
                }

                var changed = false;
                foreach (var e in group)
                {
                    // Only put the old value back if nothing else changed the field since.
                    if (GetField(item, e.Field)?.SequenceEqual(e.After, StringComparer.Ordinal) == true)
                    {
                        SetField(item, e.Field, e.Before);
                        changed = true;
                        restored++;
                    }
                    else
                    {
                        skipped++;
                    }
                }

                if (changed)
                {
                    await _libraryManager.UpdateItemAsync(item, item.GetParent(), ItemUpdateType.MetadataImport, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var nfoRestored = RestoreNfoBackups(BackupName(latest));
            File.Move(latest, Path.ChangeExtension(latest, ".undone.json"), overwrite: true);
            var msg = $"Undo of {Path.GetFileName(latest)} at {DateTime.Now:yyyy-MM-dd HH:mm}: restored {restored} fields, " +
                      $"skipped {skipped} that had changed since or whose item is gone" +
                      (nfoRestored > 0 ? $", put back {nfoRestored} album.nfo files" : string.Empty) + ". Dry run is back on.";
            plugin.Change(c => c.LastRunReport = msg);
            _logger.LogInformation("TaggerFin: {Message}", msg);
            Log("Undo", "Undo the last run", msg, undoStarted);
            progress.Report(100);
            return msg;
        }
        finally
        {
            _running.Release();
        }
    }

    /// <summary>What writing album.nfo files did.</summary>
    private readonly record struct NfoResult(int Written, int Unchanged, int Missing, int Failed, bool Preview)
    {
        public string Describe() => Preview
            ? $"album.nfo files: {Written} would be updated, {Unchanged} already match, {Missing} albums have none (left alone), {Failed} could not be read."
            : $"album.nfo files: {Written} updated (old copies kept), {Unchanged} already matched, {Missing} albums have none (left alone), {Failed} failed.";
    }

    /// <summary>Space used by preview reports, undo records (with their album.nfo backups), for the settings page.</summary>
    public static object StorageUsage()
    {
        static long Size(string dir) => Directory.Exists(dir)
            ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        var previews = Directory.Exists(JournalFolder) ? Directory.GetFiles(JournalFolder, "dryrun-*.json") : [];
        var runs = Directory.Exists(JournalFolder) ? Directory.GetFiles(JournalFolder, "run-*.json") : [];
        return new
        {
            Previews = previews.Length,
            PreviewBytes = previews.Sum(f => new FileInfo(f).Length),
            Runs = runs.Length,
            RunBytes = runs.Sum(f => new FileInfo(f).Length),
            NfoBackupBytes = Size(NfoBackupFolder),
            OldestRun = runs.Length == 0 ? (DateTime?)null : runs.Min(f => File.GetLastWriteTime(f)),
        };
    }

    /// <summary>
    /// Frees space: deletes preview reports (never used by Undo; the newest is kept for the report's link),
    /// and/or undo records older than the given days with their album.nfo backups. Undo works newest
    /// first, so the runs left stay undoable; the deleted ones can no longer be undone.
    /// Null if a run is going.
    /// </summary>
    public string? PurgeJournals(bool previews, int? runsOlderThanDays)
    {
        if (!_running.Wait(0))
        {
            return null;
        }

        try
        {
            long freed = 0;
            int previewCount = 0, runCount = 0;
            if (previews && Directory.Exists(JournalFolder))
            {
                foreach (var f in Directory.GetFiles(JournalFolder, "dryrun-*.json").OrderDescending(StringComparer.Ordinal).Skip(1))
                {
                    freed += new FileInfo(f).Length;
                    File.Delete(f);
                    previewCount++;
                }
            }

            if (runsOlderThanDays is { } days && Directory.Exists(JournalFolder))
            {
                var cutoff = DateTime.Now.AddDays(-Math.Clamp(days, 0, 36500));
                foreach (var f in Directory.GetFiles(JournalFolder, "run-*.json").Where(f => File.GetLastWriteTime(f) < cutoff))
                {
                    freed += new FileInfo(f).Length;
                    var backup = Path.Combine(NfoBackupFolder, BackupName(f));
                    if (Directory.Exists(backup))
                    {
                        freed += new DirectoryInfo(backup).EnumerateFiles("*", SearchOption.AllDirectories).Sum(x => x.Length);
                        Directory.Delete(backup, true);
                    }

                    File.Delete(f);
                    runCount++;
                }
            }

            _logger.LogInformation("TaggerFin purged {Previews} preview reports and {Runs} undo records, {MB} MB", previewCount, runCount, freed >> 20);
            var message = $"Deleted {previewCount} preview reports and {runCount} undo records, {Tagging.FileTagger.FormatBytes(freed)} freed.";
            Log("Purge", "Purge reports and undo records", message, DateTime.Now);
            return message;
        }
        finally
        {
            _running.Release();
        }
    }

    /// <summary>The backup folder that goes with a journal: run-20261224-172111-albumartists.json → 20261224-172111-albumartists.</summary>
    private static string BackupName(string journalPath)
    {
        var name = Path.GetFileNameWithoutExtension(journalPath);
        return name.StartsWith("run-", StringComparison.Ordinal) ? name[4..] : name;
    }

    /// <summary>
    /// Writes each album's album.nfo, keeping the old file under nfo-backups/<paramref name="backup"/>
    /// so Undo can put it back. Albums without an album.nfo are left alone.
    /// </summary>
    private async Task<NfoResult> WriteNfoAsync(
        IReadOnlyList<(MusicAlbum Album, IReadOnlyList<string>? AlbumArtists, IReadOnlyList<string>? Genres)> albums,
        string backup,
        bool preview,
        CancellationToken cancellationToken)
    {
        int written = 0, unchanged = 0, missing = 0, failed = 0;
        foreach (var (album, albumArtists, genres) in albums)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folder = album.Path is { Length: > 0 } p && Directory.Exists(p) ? p : null;
            var file = folder is null ? null : Path.Combine(folder, NfoWriter.AlbumFileName);
            if (file is null || !File.Exists(file))
            {
                missing++;
                continue;
            }

            try
            {
                var text = await File.ReadAllTextAsync(file, StrictUtf8, cancellationToken).ConfigureAwait(false);
                var updated = NfoWriter.Update(text, albumArtists, genres);
                if (updated is null)
                {
                    unchanged++;
                    continue;
                }

                if (!preview)
                {
                    var copy = SafeFile.CopyPath(Path.Combine(NfoBackupFolder, backup), file);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    if (!File.Exists(copy))
                    {
                        File.Copy(file, copy);
                    }

                    await File.WriteAllTextAsync(file, updated, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
                }

                written++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or DecoderFallbackException)
            {
                failed++;
                _logger.LogWarning("TaggerFin could not update {File}: {Error}", file, ex.Message);
            }
        }

        return new NfoResult(written, unchanged, missing, failed, preview);
    }

    /// <summary>Puts back the album.nfo files a run changed. Returns how many.</summary>
    private int RestoreNfoBackups(string backup)
    {
        var root = Path.Combine(NfoBackupFolder, backup);
        if (!Directory.Exists(root))
        {
            return 0;
        }

        var count = 0;
        foreach (var copy in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var original = SafeFile.OriginalPath(root, copy, OperatingSystem.IsWindows());
            try
            {
                File.Copy(copy, original, overwrite: true);
                count++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning("TaggerFin could not put back {File}: {Error}", original, ex.Message);
            }
        }

        Directory.Move(root, root + ".undone");
        return count;
    }

    /// <summary>
    /// "Write NFO files": every album's album.nfo gets the album artists Jellyfin has now, so changes
    /// already applied reach the files too. Genres go in for artists whose genres this plugin sets
    /// (your genre choices, or every artist when genres are included in automatic runs).
    /// </summary>
    private async Task<string> SyncNfoFilesAsync(bool preview, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance!;
        var cfg = plugin.Configuration;
        var started = DateTime.Now;
        var chosen = new HashSet<string>(cfg.GenreOverrides.Where(o => o.Genres.Count > 0).Select(o => o.Artist), StringComparer.OrdinalIgnoreCase);
        var everyArtist = cfg.OverrideAlbumGenresFromArtist || cfg.CapitaliseGenres || cfg.SplitJoinedGenres || cfg.FixNumberGenres
            || !string.IsNullOrWhiteSpace(cfg.GenreMapText);
        var skippedGenres = new HashSet<string>(cfg.SkippedGenreArtists, StringComparer.OrdinalIgnoreCase);
        var albums = Query(BaseItemKind.MusicAlbum).OfType<MusicAlbum>()
            .Where(a => a.AlbumArtists.Count > 0)
            .Select(a =>
            {
                var artist = a.AlbumArtists[0];
                var genres = !skippedGenres.Contains(artist) && (everyArtist || chosen.Contains(artist)) ? a.Genres : null;
                return (a, (IReadOnlyList<string>?)a.AlbumArtists, (IReadOnlyList<string>?)genres);
            })
            .ToList();
        progress.Report(10);

        var name = string.Format(CultureInfo.InvariantCulture, "run-{0:yyyyMMdd-HHmmssfff}-nfofiles.json", started);
        var result = await WriteNfoAsync(albums, BackupName(name), preview, cancellationToken).ConfigureAwait(false);
        if (!preview)
        {
            // So Write tags shows the NFO files as they are now, without a full file scan.
            _tagger.RefreshNfo(albums.Select(a => a.Item1));
        }

        if (!preview && result.Written > 0)
        {
            // An empty journal, so "Undo last TaggerFin run" puts these files back.
            Directory.CreateDirectory(JournalFolder);
            await File.WriteAllTextAsync(Path.Combine(JournalFolder, name), "[]", cancellationToken).ConfigureAwait(false);
        }

        var message = (preview ? "NFO preview: " : "NFO files written: ") + result.Describe();
        plugin.Change(c => c.LastRunReport = $"{started:yyyy-MM-dd HH:mm} {message}");
        _logger.LogInformation("TaggerFin: {Message}", message);
        progress.Report(100);
        return message;
    }

    /// <summary>An album Jellyfin added after <paramref name="cutoff"/>, or a song on one (or added itself after it).</summary>
    private static bool IsNew(BaseItem item, DateTime cutoff) =>
        item.DateCreated > cutoff || (item is Audio a && a.AlbumEntity is { } album && album.DateCreated > cutoff);

    private IReadOnlyList<BaseItem> Query(BaseItemKind kind, Guid parent = default) =>
        _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [kind],
            ParentId = parent,
            Recursive = true,
            IsVirtualItem = false,
        });

    /// <summary>The item's MusicBrainz ID for <paramref name="provider"/>, if it holds exactly one.</summary>
    internal static string? SingleId(IHasProviderIds item, MetadataProvider provider)
    {
        var raw = item.GetProviderId(provider);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var parts = raw.Split(IdSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 1 && Guid.TryParse(parts[0], out _) ? parts[0].ToLowerInvariant() : null;
    }

    private static Dictionary<string, string[]> BuildGenreLookup(
        IEnumerable<MusicArtist> artists, Dictionary<string, string> currentId)
    {
        // Keyed by canonical MusicBrainz ID when known, else by name key.
        var lookup = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in artists.Where(a => a.Genres.Length > 0))
        {
            var id = SingleId(a, MetadataProvider.MusicBrainzArtist);
            var key = id is not null && currentId.TryGetValue(id, out var c) ? c : "name:" + NameNormalizer.Key(a.Name);
            lookup.TryAdd(key, a.Genres);
        }

        return lookup;
    }

    private static string[]? GenresFor(
        IReadOnlyList<string> albumArtists, Dictionary<string, string[]> lookup, ArtistResolver resolver)
    {
        if (albumArtists.Count == 0)
        {
            return null;
        }

        var r = resolver.Resolve(albumArtists[0]);
        if (r.Mbid is not null && lookup.TryGetValue(r.Mbid, out var byId))
        {
            return byId;
        }

        return lookup.GetValueOrDefault("name:" + NameNormalizer.Key(albumArtists[0]));
    }

    private void EnsureArtistEntities(
        IEnumerable<string> names, Dictionary<string, CanonicalArtist> canonical, ArtistResolver resolver)
    {
        // Jellyfin's own artist validator also does this on the next scan; doing it now means the
        // unified artist page exists straight away. Pages for old spellings disappear on that scan.
        foreach (var name in names)
        {
            try
            {
                var entity = _libraryManager.GetArtist(name);
                var mbid = resolver.Resolve(name).Mbid;
                if (entity is not null && mbid is not null && canonical.ContainsKey(mbid)
                    && string.IsNullOrEmpty(entity.GetProviderId(MetadataProvider.MusicBrainzArtist)))
                {
                    entity.SetProviderId(MetadataProvider.MusicBrainzArtist, mbid);
                    _libraryManager.UpdateItemAsync(entity, entity.GetParent(), ItemUpdateType.MetadataImport, CancellationToken.None)
                        .GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not prepare the artist page for {Name}", name);
            }
        }
    }

    private static IReadOnlyList<string>? GetField(BaseItem item, string field) => field switch
    {
        FieldArtists when item is IHasArtist a => a.Artists,
        FieldAlbumArtists when item is IHasAlbumArtist aa => aa.AlbumArtists,
        FieldGenres => item.Genres,
        _ => null,
    };

    private static void SetField(BaseItem item, string field, string[] value)
    {
        switch (field)
        {
            case FieldArtists when item is IHasArtist a:
                a.Artists = value;
                break;
            case FieldAlbumArtists when item is IHasAlbumArtist aa:
                aa.AlbumArtists = value;
                break;
            case FieldGenres:
                item.Genres = value;
                break;
        }
    }

    private static string BuildReport(
        (int Albums, int Changes)? newAlbums,
        RunScope scope,
        int unknownsSkipped,
        HashSet<(string, string)> skippedRenames,
        int songsAligned,
        bool dryRun, DateTime started, int artists, int albums, int tracks, int ids, int resolvedIds,
        List<string> unreachable, List<string> notFound,
        Dictionary<(string From, string To), (int Count, ResolveSource Source)> renames,
        int planned, int applied, int failed, ArtistResolver resolver, string journalPath)
    {
        var sb = new StringBuilder();
        var what = scope switch { RunScope.AlbumArtists => "album artists", RunScope.Genres => "genres", _ => "automatic run" };
        sb.AppendLine(CultureInfo.InvariantCulture, $"TaggerFin, {what}, {(dryRun ? "DRY RUN (nothing was changed)" : "real run")}, {started:yyyy-MM-dd HH:mm}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Library: {artists} artists, {albums} albums, {tracks} tracks.");
        sb.AppendLine(CultureInfo.InvariantCulture, $"MusicBrainz: {resolvedIds} of {ids} artist IDs resolved; {notFound.Count} not found; {unreachable.Count} unreachable.");
        sb.AppendLine(dryRun
            ? $"Would change {planned} fields. Press Apply to make them."
            : $"Changed {planned} fields on {applied} items; {failed} items failed.");
        if (newAlbums is { } n)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"New albums since the last scan: {n.Albums}; applied {n.Changes} changes to them and their songs.");
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"Skipped: {skippedRenames.Count} renames you ignored, {unknownsSkipped} changes involving unknown/placeholder names.");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Songs whose album artist differed from their album's, set to the album's: {songsAligned}.");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Per-item list: {journalPath}");
        sb.AppendLine();

        if (scope == RunScope.Genres)
        {
            sb.AppendLine("Genre changes per album artist are listed under Unify › Genres.");
            return sb.ToString();
        }

        sb.AppendLine("Album artist renames (old spelling => artist's name, how it matched, credits):");
        if (renames.Count == 0)
        {
            sb.AppendLine("  none");
        }

        foreach (var group in renames.OrderBy(r => r.Key.To, StringComparer.OrdinalIgnoreCase).ThenByDescending(r => r.Value.Count))
        {
            var skipped = skippedRenames.Contains(group.Key) ? "   SKIPPED" : string.Empty;
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {group.Key.From} => {group.Key.To}   ({group.Value.Source}, {group.Value.Count}){skipped}");
        }

        var ambiguous = resolver.AmbiguousKeys.ToList();
        if (ambiguous.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Left alone, the name fits more than one MusicBrainz artist (add a manual rule to choose):");
            foreach (var (_, names) in ambiguous.Take(100))
            {
                sb.AppendLine("  " + string.Join("  |  ", names));
            }
        }

        if (notFound.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("MusicBrainz IDs in the library that MusicBrainz does not know:");
            foreach (var id in notFound.Take(100))
            {
                sb.AppendLine("  " + id);
            }
        }

        if (unreachable.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"{unreachable.Count} artist IDs could not be fetched this run (MusicBrainz busy or offline); they are retried next run.");
        }

        return sb.ToString();
    }

    private static string Truncate(string text, int maxLines)
    {
        var lines = text.Split('\n');
        return lines.Length <= maxLines
            ? text
            : string.Join('\n', lines.Take(maxLines)) + $"\n… {lines.Length - maxLines} more lines in last-run-report.txt";
    }
}

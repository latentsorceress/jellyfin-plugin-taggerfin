using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.TaggerFin.Configuration;
using Jellyfin.Plugin.TaggerFin.Unify;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TaggerFin.Tagging;

/// <summary>One field of one file: what the file has, and what Jellyfin has.</summary>
public sealed class FieldChange
{
    public string Field { get; set; } = string.Empty;

    public string InFile { get; set; } = string.Empty;

    public string InJellyfin { get; set; } = string.Empty;
}

/// <summary>How one album's files compare with Jellyfin, from the last scan.</summary>
public sealed class AlbumScan
{
    public DateTime Scanned { get; set; }

    /// <summary>False when only album.nfo was checked (after Write NFO files), not the music files.</summary>
    public bool FilesScanned { get; set; }

    public int Files { get; set; }

    public int Unreadable { get; set; }

    /// <summary>Files whose album artist or genres differ from Jellyfin's.</summary>
    public int NamesGenres { get; set; }

    /// <summary>Files where any other field differs (null in scans saved before this was counted).</summary>
    public int? OtherFields { get; set; }

    /// <summary>Files differing, per field (all fields, both processes).</summary>
    public Dictionary<string, int> ByField { get; set; } = [];

    /// <summary>album.nfo against Jellyfin's album artists and genres: "matches", "differs" or "none".</summary>
    public string Nfo { get; set; } = "none";

    /// <summary>Files that differ in at least one of the process's fields.</summary>
    public int Differing(string process) => process == TagFields.ProcessNamesGenres
        ? NamesGenres
        : OtherFields ?? TagFields.ByProcess[TagFields.ProcessOther].Max(f => ByField.GetValueOrDefault(f));
}

/// <summary>One file a batch would change.</summary>
public sealed class FilePreview
{
    public Guid AlbumId { get; set; }

    public string Album { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    public List<FieldChange> Changes { get; set; } = [];
}

/// <summary>What a batch would do, file by file.</summary>
public sealed class TagPreview
{
    public int Albums { get; set; }

    public int FilesToWrite { get; set; }

    public int FilesUnchanged { get; set; }

    public List<string> Unsupported { get; set; } = [];

    public List<string> Refused { get; set; } = [];

    public List<FilePreview> Files { get; set; } = [];
}

/// <summary>One file a batch wrote: where its backup is, and how it looked right after the write.</summary>
public sealed class BatchFile
{
    public string Path { get; set; } = string.Empty;

    public string Backup { get; set; } = string.Empty;

    /// <summary>The album it belongs to (empty in batches from older versions).</summary>
    public Guid Album { get; set; }

    public long Size { get; set; }

    public long WrittenTicks { get; set; }
}

/// <summary>A batch of tag writes, kept (with the backups) for Undo until the retention runs out.</summary>
public sealed class TagBatch
{
    public string Id { get; set; } = string.Empty;

    public DateTime Created { get; set; }

    public string Process { get; set; } = string.Empty;

    public string[] Fields { get; set; } = [];

    public List<Guid> Albums { get; set; } = [];

    public List<string> AlbumNames { get; set; } = [];

    public List<BatchFile> Files { get; set; } = [];

    public int Failed { get; set; }

    public bool Undone { get; set; }

    /// <summary>The backups were deleted to free space: the batch is listed, but can't be undone.</summary>
    public bool Purged { get; set; }

    /// <summary>Space the batch's backups take now (filled in when listed).</summary>
    public long BackupBytes { get; set; }

    public string Message { get; set; } = string.Empty;

    public DateTime? Expires { get; set; }
}

/// <summary>
/// Write tags: copies what Jellyfin has into the music files' own tags, in small batches you
/// choose, after a preview, with a backup of every file and a check of every file after writing.
/// </summary>
public sealed class FileTagger
{
    public const int MaxAlbumsPerBatch = 50;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<FileTagger> _logger;
    private readonly SemaphoreSlim _running = new(1, 1);
    private readonly ActionLog _log;
    private readonly TagQueue _scans;
    private readonly TagQueue _writes;
    private readonly HashSet<Guid> _openAlbums = [];

    public FileTagger(ILibraryManager libraryManager, ActionLog log, ILogger<FileTagger> logger)
    {
        _log = log;
        _libraryManager = libraryManager;
        _logger = logger;
        _scans = new TagQueue(new SemaphoreSlim(1, 1), log, logger);
        _writes = new TagQueue(_running, log, logger);
    }

    private static string BackupRoot => System.IO.Path.Combine(Plugin.Instance!.DataFolderPath, "tag-backups");

    private static int BackupDays => Math.Clamp(Plugin.Instance!.Configuration.TagBackupDays, 1, 3650);

    private static string ScanPath => System.IO.Path.Combine(Plugin.Instance!.DataFolderPath, "tag-scan.json");

    private readonly object _scanLock = new();
    private Dictionary<Guid, AlbumScan>? _scan;

    /// <summary>The last scan's results per album (empty before the first scan).</summary>
    public IReadOnlyDictionary<Guid, AlbumScan> ScanResults()
    {
        lock (_scanLock)
        {
            _scan ??= SafeFile.ReadJson<Dictionary<Guid, AlbumScan>>(ScanPath) ?? [];
            return new Dictionary<Guid, AlbumScan>(_scan);
        }
    }

    /// <summary>
    /// Queues reading every file's tags (read only) and comparing them with Jellyfin and album.nfo,
    /// so the picker can show which albums need tagging. Then checks which albums need unify.
    /// </summary>
    public void StartScan(UnifyCheck checkUnify)
    {
        // Pressing the button again doesn't line up a second full scan.
        if (!_scans.Jobs().Any(j => j.Title == FullScan && j.Finished is null))
        {
            _scans.Add(new TagJob { Kind = TagQueue.Scan, Title = FullScan, Work = job => ScanAndCheck(Albums(), job, checkUnify, null) });
        }
    }

    private const string FullScan = "Scan all music";

    /// <summary>
    /// The same, reading only the albums that are new or whose songs changed since they were last read.
    /// With <paramref name="songs"/>, only looks at those songs' albums, for unify too.
    /// </summary>
    public async Task ScanNewAsync(UnifyCheck checkUnify, IReadOnlyList<Guid>? songs, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var job = _scans.Add(new TagJob
        {
            Kind = TagQueue.Scan,
            Title = songs is null ? "Scan new music" : "Scan added music",
            Work = job =>
            {
                job.Report(0, "Looking for new music files");
                if (songs is not null)
                {
                    var added = songs.Select(id => (_libraryManager.GetItemById(id) as Audio)?.AlbumEntity).OfType<MusicAlbum>()
                        .DistinctBy(a => a.Id).ToList();
                    return added.Count == 0
                        ? "The added songs are not in an album, or are gone again."
                        : ScanAndCheck(added, job, checkUnify, progress, onlyThese: true);
                }

                var scans = ScanResults();
                var albums = Albums().Where(a =>
                {
                    job.Stop.Token.ThrowIfCancellationRequested();
                    return NeedsScan(scans.GetValueOrDefault(a.Id), Tracks(a).Select(t => t.DateLastSaved).ToList());
                }).ToList();
                return ScanAndCheck(albums, job, checkUnify, progress);
            },
        });
        using var stop = cancellationToken.Register(() => _scans.Cancel(job.Id));
        await job.Completion.Task.ConfigureAwait(false);
    }

    /// <summary>True for an album whose files were never read, or had songs added, removed or saved by Jellyfin since.</summary>
    internal static bool NeedsScan(AlbumScan? scan, IReadOnlyList<DateTime> songsSavedUtc) =>
        scan is not { FilesScanned: true }
        || scan.Files != songsSavedUtc.Count
        || songsSavedUtc.Any(d => d.Ticks > scan.Scanned.ToUniversalTime().Ticks);

    /// <summary>Finds which albums (null: of the whole library) need unify, reporting percentages. Changes nothing.</summary>
    public delegate Task<string> UnifyCheck(IReadOnlySet<Guid>? albums, Action<double> progress, CancellationToken cancellationToken);

    /// <summary>Both halves of a scan: which files need tags, and which albums need unify.</summary>
    private string ScanAndCheck(List<MusicAlbum> albums, TagJob job, UnifyCheck checkUnify, IProgress<double>? progress, bool onlyThese = false)
    {
        const double FilesShare = 90;
        void Report(double percent, string message)
        {
            progress?.Report(percent);
            job.Report(percent, message);
        }

        var i = 0;
        foreach (var album in albums)
        {
            if (job.Stop.IsCancellationRequested)
            {
                SaveScan();
                job.Stop.Token.ThrowIfCancellationRequested();
            }

            ScanAndStore(album);
            i++;
            Report(FilesShare * i / albums.Count, $"Reading tags: album {i} of {albums.Count}");
            if (i % 25 == 0)
            {
                SaveScan();
            }
        }

        if (!onlyThese)
        {
            ForgetGoneAlbums();
        }

        SaveScan();
        Report(FilesShare, "Checking names and genres");
        var unify = checkUnify(
            onlyThese ? albums.Select(a => a.Id).ToHashSet() : null,
            p => Report(FilesShare + ((100 - FilesShare) * p / 100), "Checking names and genres"),
            job.Stop.Token).GetAwaiter().GetResult();
        var scans = ScanResults();
        var tags = onlyThese ? albums.Count(a => scans.GetValueOrDefault(a.Id)?.NamesGenres > 0) : scans.Values.Count(s => s.NamesGenres > 0);
        return (albums.Count == 0 ? "No new or changed files." : $"Read {albums.Count} album{(albums.Count == 1 ? string.Empty : "s")}.")
            + $" {(onlyThese ? "Of these" : "In the whole library")}, {unify} and {tags} {(tags == 1 ? "needs" : "need")} album artist or genre tags.";
    }

    /// <summary>Drops the results of albums no longer in Jellyfin, so they aren't counted.</summary>
    private void ForgetGoneAlbums()
    {
        var here = Albums().Select(a => a.Id).ToHashSet();
        lock (_scanLock)
        {
            ScanResults();
            foreach (var id in _scan!.Keys.Where(id => !here.Contains(id)).ToList())
            {
                _scan.Remove(id);
            }
        }
    }

    /// <summary>
    /// Reads just these albums' files (read only) and stores the results, for the page being browsed.
    /// Skipped while a batch is being written, so the page never waits for one.
    /// </summary>
    public void ScanSome(IEnumerable<Guid> ids)
    {
        if (!_running.Wait(0))
        {
            return;
        }

        try
        {
            var wanted = ids.ToHashSet();
            foreach (var album in Albums().Where(a => wanted.Contains(a.Id)))
            {
                ScanAndStore(album);
            }

            SaveScan();
        }
        finally
        {
            _running.Release();
        }
    }

    private AlbumScan ScanAndStore(MusicAlbum album) => WithAlbum(album.Id, () =>
    {
        var result = ScanAlbum(album);
        lock (_scanLock)
        {
            ScanResults();
            _scan![album.Id] = result;
        }

        return result;
    });

    /// <summary>
    /// Scans and writes run side by side, but never on the same album: a scan would read half-written
    /// files, or store what it read before the write.
    /// </summary>
    private T WithAlbum<T>(Guid albumId, Func<T> work)
    {
        lock (_openAlbums)
        {
            while (!_openAlbums.Add(albumId))
            {
                Monitor.Wait(_openAlbums);
            }
        }

        try
        {
            return work();
        }
        finally
        {
            lock (_openAlbums)
            {
                _openAlbums.Remove(albumId);
                Monitor.PulseAll(_openAlbums);
            }
        }
    }

    private AlbumScan ScanAlbum(MusicAlbum album)
    {
        var scan = new AlbumScan { Scanned = DateTime.Now, Nfo = NfoState(album), FilesScanned = true, OtherFields = 0 };
        var all = TagFields.ByProcess.Values.SelectMany(f => f).ToArray();
        foreach (var track in Tracks(album))
        {
            scan.Files++;
            try
            {
                using var file = TagLib.File.Create(track.Path, TagLib.ReadStyle.None);
                var changes = Plan(file, track, album, all);
                foreach (var field in changes.Select(c => c.Field).Distinct())
                {
                    scan.ByField[field] = scan.ByField.GetValueOrDefault(field) + 1;
                }

                if (changes.Any(c => c.Field is TagFields.AlbumArtists or TagFields.Genres))
                {
                    scan.NamesGenres++;
                }

                if (changes.Any(c => c.Field is not (TagFields.AlbumArtists or TagFields.Genres)))
                {
                    scan.OtherFields++;
                }
            }
            catch (Exception)
            {
                // Damaged files make the tag library throw all sorts; one must not end the scan.
                scan.Unreadable++;
            }
        }

        return scan;
    }

    /// <summary>Re-checks album.nfo for these albums (cheap; the music files are not read).</summary>
    public void RefreshNfo(IEnumerable<MusicAlbum> albums)
    {
        lock (_scanLock)
        {
            ScanResults();
            foreach (var album in albums)
            {
                if (_scan!.TryGetValue(album.Id, out var s))
                {
                    s.Nfo = NfoState(album);
                }
                else
                {
                    _scan[album.Id] = new AlbumScan { Scanned = DateTime.Now, Nfo = NfoState(album) };
                }
            }
        }

        SaveScan();
    }

    private static string NfoState(MusicAlbum album)
    {
        var path = album.Path is { Length: > 0 } p ? System.IO.Path.Combine(p, NfoWriter.AlbumFileName) : null;
        if (path is null || !File.Exists(path))
        {
            return "none";
        }

        try
        {
            using var text = File.OpenText(path);
            var root = NfoWriter.Load(text).Root;
            var artists = root?.Elements("albumartist").Select(e => e.Value.Trim()).ToList() ?? [];
            var genres = root?.Elements("genre").Select(e => e.Value.Trim()).ToList() ?? [];
            var same = artists.SequenceEqual(album.AlbumArtists, StringComparer.Ordinal)
                && (genres.Count == 0 || genres.SequenceEqual(album.Genres, StringComparer.Ordinal));
            return same ? "matches" : "differs";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return "differs";
        }
    }

    private void SaveScan()
    {
        lock (_scanLock)
        {
            if (_scan is not null)
            {
                SafeFile.Write(ScanPath, JsonSerializer.Serialize(_scan));
            }
        }
    }

    public bool IsScanning => _scans.IsWorking;

    /// <summary>Running, waiting and just finished: the writes and undos, and the scans beside them.</summary>
    public List<TagJob> Jobs() => [.. _writes.Jobs(), .. _scans.Jobs()];

    public bool Cancel(string jobId) => _writes.Cancel(jobId) || _scans.Cancel(jobId);

    /// <summary>The tag library's version, or null if it cannot be loaded.</summary>
    public static string? LibraryVersion()
    {
        try
        {
            return typeof(TagLib.File).Assembly.GetName().Version?.ToString();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Every album, for the picker.</summary>
    public List<MusicAlbum> Albums() => _libraryManager.GetItemList(new InternalItemsQuery
    {
        IncludeItemTypes = [BaseItemKind.MusicAlbum],
        Recursive = true,
        IsVirtualItem = false,
    }).OfType<MusicAlbum>().ToList();

    /// <summary>What writing these albums would change, file by file. Reads the files; changes nothing.</summary>
    public TagPreview Preview(string process, string[] fields, IReadOnlyList<Guid> albumIds, CancellationToken cancellationToken)
    {
        var preview = new TagPreview();
        foreach (var album in Resolve(process, albumIds, preview.Refused))
        {
            preview.Albums++;
            foreach (var track in Tracks(album))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var file = TagLib.File.Create(track.Path);
                    var changes = Plan(file, track, album, fields);
                    if (changes.Count == 0)
                    {
                        preview.FilesUnchanged++;
                        continue;
                    }

                    preview.FilesToWrite++;
                    preview.Files.Add(new FilePreview { AlbumId = album.Id, Album = album.Name, Path = track.Path, Changes = changes });
                }
                catch (Exception ex)
                {
                    preview.Unsupported.Add($"{track.Path}: {ex.Message}");
                }
            }
        }

        return preview;
    }

    /// <summary>Queues a batch. Batches go one at a time, beside any scan.</summary>
    public void StartWrite(string process, string[] fields, IReadOnlyList<Guid> albumIds)
    {
        var names = albumIds.Select(id => _libraryManager.GetItemById(id)?.Name).OfType<string>().ToList();
        _writes.Add(new TagJob
        {
            Kind = TagQueue.Write,
            Title = $"Write {(process == TagFields.ProcessNamesGenres ? "album artist & genres" : "other fields")}: {Shorten(names)}",
            Work = job => Write(process, fields, albumIds, job),
        });
    }

    /// <summary>Queues putting a batch's files back.</summary>
    public void StartUndo(string batchId)
    {
        var names = Batches().FirstOrDefault(b => b.Id == batchId)?.AlbumNames ?? [];
        _writes.Add(new TagJob { Kind = TagQueue.Undo, Title = $"Undo: {Shorten(names)}", Work = job => Undo(batchId, job) });
    }

    internal static string Shorten(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(2)) + (names.Count > 2 ? $" and {names.Count - 2} more" : string.Empty);

    /// <summary>
    /// Deletes the backups of one batch (or every batch, with null) to free space, keeping its record,
    /// so it stays listed and its albums still count as written. It can't be undone after that.
    /// </summary>
    public string? Purge(string? batchId)
    {
        if (!_running.Wait(0))
        {
            return null;
        }

        try
        {
            long freed = 0;
            var count = 0;
            foreach (var batch in Batches().Where(b => !b.Purged && (batchId is null || b.Id == batchId)))
            {
                var folder = System.IO.Path.Combine(BackupRoot, batch.Id);
                var files = System.IO.Path.Combine(folder, "files");
                freed += batch.BackupBytes;
                if (Directory.Exists(files))
                {
                    Directory.Delete(files, true);
                }

                batch.Purged = true;
                batch.BackupBytes = 0;
                Save(batch, folder);
                count++;
            }

            _logger.LogInformation("TaggerFin purged the backups of {Count} tag batches, {MB} MB", count, freed >> 20);
            var message = $"Purged the backups of {count} batch{(count == 1 ? string.Empty : "es")}, {FormatBytes(freed)} freed.";
            _log.Add(new LogEntry { Started = DateTime.Now, Finished = DateTime.Now, Kind = "Purge", Title = "Purge tag backups", Message = message });
            return message;
        }
        finally
        {
            _running.Release();
        }
    }

    public static string FormatBytes(long bytes) => bytes >= 1L << 30
        ? $"{bytes / (double)(1L << 30):0.0} GB"
        : $"{bytes / (double)(1L << 20):0.0} MB";

    /// <summary>The batches still kept, newest first. Prunes those past the retention first.</summary>
    public List<TagBatch> Batches()
    {
        Prune();
        if (!Directory.Exists(BackupRoot))
        {
            return [];
        }

        return Directory.GetDirectories(BackupRoot)
            .Select(d => System.IO.Path.Combine(d, "batch.json"))
            .Select(SafeFile.ReadJson<TagBatch>)
            .OfType<TagBatch>()
            .Select(b =>
            {
                var files = System.IO.Path.Combine(BackupRoot, b.Id, "files");
                b.BackupBytes = Directory.Exists(files)
                    ? new DirectoryInfo(files).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
                    : 0;
                return b;
            })
            .OrderByDescending(b => b.Created)
            .ToList();
    }

    private string Write(string process, string[] fields, IReadOnlyList<Guid> albumIds, TagJob job)
    {
        var plugin = Plugin.Instance!;
        if (!plugin.Configuration.TagWritingEnabled)
        {
            job.Problem = true;
            return "Not started: writing tags was turned off while this waited.";
        }

        job.Report(0, "Getting ready");
        Prune();

        var refused = new List<string>();
        var albums = Resolve(process, albumIds, refused);
        var started = DateTime.Now;
        var batch = new TagBatch
        {
            Id = string.Format(CultureInfo.InvariantCulture, "{0:yyyyMMdd-HHmmssfff}-{1}", started, process.ToLowerInvariant()),
            Created = started,
            Process = process,
            Fields = fields,
            Expires = started.AddDays(BackupDays),
            Message = "Not finished.",
        };
        // Queued batches can start in the same second; each needs a folder (and so an Undo) of its own.
        var baseId = batch.Id;
        for (var n = 2; Directory.Exists(System.IO.Path.Combine(BackupRoot, batch.Id)); n++)
        {
            batch.Id = $"{baseId}-{n}";
        }

        var folder = System.IO.Path.Combine(BackupRoot, batch.Id);
        Directory.CreateDirectory(folder);

        // Room for a copy of every file, plus 1 GB to spare.
        var tracks = albums.ToDictionary(a => a.Id, a => Tracks(a).ToList());
        var total = tracks.Values.Sum(t => t.Count);
        var needed = tracks.Values.SelectMany(t => t).Select(t => new FileInfo(t.Path)).Where(f => f.Exists).Sum(f => f.Length);
        var free = new DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(folder))!).AvailableFreeSpace;
        if (free < needed + (1L << 30))
        {
            Directory.Delete(folder, true);
            job.Problem = true;
            return $"Not started: the backups need {needed / (1 << 20)} MB and only {free / (1 << 20)} MB is free.";
        }

        int done = 0, files = 0, written = 0, unchanged = 0, albumsWritten = 0;
        string? stop = null;
        foreach (var album in albums)
        {
            var albumOk = true;
            var writtenBefore = written;
            WithAlbum(album.Id, () =>
            {
                foreach (var track in tracks[album.Id])
                {
                    job.Report(100.0 * files++ / total, $"File {files} of {total}, album {done + 1} of {albums.Count}: {album.Name}");
                    try
                    {
                        var result = WriteOne(track, album, fields, folder);
                        if (result is null)
                        {
                            unchanged++;
                            continue;
                        }

                        // Recorded file by file, so Undo works even if Jellyfin stops halfway.
                        batch.Files.Add(result);
                        written++;
                        Save(batch, folder);
                    }
                    catch (Exception ex) when (ex is TagLib.UnsupportedFormatException or TagLib.CorruptFileException)
                    {
                        // Not a format the tag library writes: the file is left exactly as it was.
                        _logger.LogInformation("TaggerFin left {File} alone: {Error}", track.Path, ex.Message);
                        job.Details.Add($"Left alone, can't be read: {track.Path} ({ex.Message})");
                    }
                    catch (Exception ex)
                    {
                        batch.Failed++;
                        albumOk = false;
                        stop = $"Stopped at {track.Path}: {ex.Message}";
                        _logger.LogError(ex, "TaggerFin stopped writing tags at {File}", track.Path);
                        break;
                    }
                }

                return albumOk;
            });
            albumsWritten += written > writtenBefore ? 1 : 0;
            job.Details.Add($"{album.AlbumArtists.FirstOrDefault()} - {album.Name}: {written - writtenBefore} of {tracks[album.Id].Count} files written" +
                (albumOk ? string.Empty : ", then stopped"));

            if (albumOk)
            {
                batch.Albums.Add(album.Id);
                batch.AlbumNames.Add($"{album.AlbumArtists.FirstOrDefault()} - {album.Name}");
                plugin.Change(c => c.WrittenAlbums =
                [
                    .. c.WrittenAlbums.Where(w => w.AlbumId != album.Id || w.Process != process),
                    new WrittenAlbum { AlbumId = album.Id, Process = process, Written = started, Batch = batch.Id },
                ]);
            }

            // What the files look like now, for the picker.
            ScanAndStore(album);

            done++;
            Save(batch, folder);
            if (stop is not null)
            {
                break;
            }
        }

        job.Details.AddRange(refused.Select(x => "Refused: " + x));
        batch.Message = (stop is null ? "Done" : stop) +
            $". {written} files written in {albumsWritten} albums, {unchanged} already matched" +
            (refused.Count > 0 ? $", {refused.Count} albums refused (written before or not found)" : string.Empty) + ".";
        job.Problem = stop is not null || albums.Count == 0;
        Save(batch, folder);
        SaveScan();
        _logger.LogInformation("TaggerFin tag batch {Batch}: {Message}", batch.Id, batch.Message);
        return batch.Message;
    }

    /// <summary>
    /// Writes one file: backup, write, re-read, check. Returns null if it already matched. If the
    /// check fails, the backup is copied back and an exception stops the batch.
    /// </summary>
    private BatchFile? WriteOne(Audio track, MusicAlbum album, string[] fields, string folder)
    {
        Dictionary<string, string> before;
        List<FieldChange> changes;
        using (var file = TagLib.File.Create(track.Path))
        {
            before = Snapshot(file);
            changes = Plan(file, track, album, fields);
        }

        if (changes.Count == 0)
        {
            return null;
        }

        var backup = SafeFile.CopyPath(System.IO.Path.Combine(folder, "files"), track.Path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(backup)!);
        File.Copy(track.Path, backup, overwrite: false);

        var written = changes.Select(c => c.Field).ToArray();
        try
        {
            using (var file = TagLib.File.Create(track.Path))
            {
                Apply(file, track, album, written);
                file.Save();
            }

            using (var check = TagLib.File.Create(track.Path))
            {
                var after = Snapshot(check);
                var unexpected = TagFields.UnexpectedChanges(before, after, written);
                if (unexpected.Count > 0)
                {
                    throw new InvalidOperationException("other tags changed too (" + string.Join(", ", unexpected) + "); the file was put back");
                }

                var still = Plan(check, track, album, written);
                if (still.Count > 0)
                {
                    throw new InvalidOperationException("the new values did not read back (" + string.Join(", ", still.Select(c => c.Field)) + "); the file was put back");
                }
            }
        }
        catch
        {
            File.Copy(backup, track.Path, overwrite: true);
            throw;
        }

        var info = new FileInfo(track.Path);
        return new BatchFile { Path = track.Path, Backup = backup, Album = album.Id, Size = info.Length, WrittenTicks = info.LastWriteTimeUtc.Ticks };
    }

    private string Undo(string batchId, TagJob job)
    {
        var folder = System.IO.Path.Combine(BackupRoot, System.IO.Path.GetFileName(batchId));
        var path = System.IO.Path.Combine(folder, "batch.json");
        job.Problem = true;
        if (SafeFile.ReadJson<TagBatch>(path) is not { } batch)
        {
            return "That batch is gone (its backups were pruned or deleted).";
        }

        if (batch.Undone)
        {
            return "That batch was already undone.";
        }

        if (batch.Purged)
        {
            return "That batch's backups were purged, so it can't be undone.";
        }

        job.Problem = false;
        int restored = 0, changedSince = 0, failed = 0, i = 0;
        foreach (var f in batch.Files)
        {
            job.Report(100.0 * i++ / batch.Files.Count, $"Putting back file {i} of {batch.Files.Count}");
            try
            {
                if (WithAlbum(f.Album, () => PutBack(f)))
                {
                    restored++;
                }
                else
                {
                    changedSince++;
                    job.Details.Add($"Left alone, changed since: {f.Path}");
                    _logger.LogWarning("TaggerFin did not put back {File}: it changed after the batch", f.Path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                job.Details.Add($"Could not put back {f.Path}: {ex.Message}");
                _logger.LogError(ex, "TaggerFin could not put back {File}", f.Path);
            }
        }

        Plugin.Instance!.Change(c => c.WrittenAlbums = [.. c.WrittenAlbums.Where(w => w.Batch != batch.Id)]);
        foreach (var album in batch.Albums.Union(batch.Files.Select(f => f.Album)).Where(id => id != Guid.Empty)
            .Select(id => _libraryManager.GetItemById(id)).OfType<MusicAlbum>())
        {
            ScanAndStore(album);
        }

        SaveScan();
        if (failed > 0)
        {
            // Not marked undone: the backups are still there to try again.
            job.Problem = true;
            return $"Put back {restored} files; {failed} could not be written. Fix that and press Undo again.";
        }

        batch.Undone = true;
        batch.Message += $" Undone {DateTime.Now:yyyy-MM-dd HH:mm}: {restored} files put back, {changedSince} left alone because they changed since.";
        Save(batch, folder);
        return $"Put back {restored} files" + (changedSince > 0 ? $"; {changedSince} had changed since and were left alone" : string.Empty) + ".";
    }

    /// <summary>Copies the backup back, but only if nothing changed the file since the batch wrote it (then false).</summary>
    private static bool PutBack(BatchFile f)
    {
        var info = new FileInfo(f.Path);
        if (!info.Exists || info.Length != f.Size || info.LastWriteTimeUtc.Ticks != f.WrittenTicks || !File.Exists(f.Backup))
        {
            return false;
        }

        File.Copy(f.Backup, f.Path, overwrite: true);
        return true;
    }

    private void Prune()
    {
        if (!Directory.Exists(BackupRoot))
        {
            return;
        }

        var days = BackupDays;
        foreach (var dir in Directory.GetDirectories(BackupRoot))
        {
            var path = System.IO.Path.Combine(dir, "batch.json");
            // Without a readable record, go by the folder: never delete backups early.
            var created = SafeFile.ReadJson<TagBatch>(path)?.Created ?? Directory.GetCreationTime(dir);
            if (created < DateTime.Now.AddDays(-days))
            {
                Directory.Delete(dir, true);
                _logger.LogInformation("TaggerFin removed tag backups older than {Days} days: {Folder}", days, dir);
            }
        }
    }

    private static void Save(TagBatch batch, string folder) =>
        SafeFile.Write(System.IO.Path.Combine(folder, "batch.json"), JsonSerializer.Serialize(batch, Json));

    /// <summary>The albums asked for, minus those already written by this process (listed in <paramref name="refused"/>).</summary>
    private List<MusicAlbum> Resolve(string process, IReadOnlyList<Guid> albumIds, List<string> refused)
    {
        var written = Plugin.Instance!.Configuration.WrittenAlbums.Where(w => w.Process == process).Select(w => w.AlbumId).ToHashSet();
        var albums = new List<MusicAlbum>();
        foreach (var id in albumIds.Distinct().Take(MaxAlbumsPerBatch))
        {
            if (_libraryManager.GetItemById(id) is not MusicAlbum album)
            {
                refused.Add($"{id}: not found");
            }
            else if (written.Contains(id))
            {
                refused.Add($"{album.Name}: written before");
            }
            else
            {
                albums.Add(album);
            }
        }

        return albums;
    }

    private IEnumerable<Audio> Tracks(MusicAlbum album) => _libraryManager.GetItemList(new InternalItemsQuery
    {
        ParentId = album.Id,
        IncludeItemTypes = [BaseItemKind.Audio],
        Recursive = true,
        IsVirtualItem = false,
    }).OfType<Audio>().Where(t => !string.IsNullOrEmpty(t.Path) && File.Exists(t.Path));

    internal static bool IsBadGenre(string genre) =>
        genre.IndexOfAny([';', '|', '\0']) >= 0 || genre.Trim().Trim('(', ')').All(char.IsAsciiDigit);

    /// <summary>The fields where the file differs from Jellyfin. A field Jellyfin has no value for is never planned.</summary>
    private static List<FieldChange> Plan(TagLib.File file, Audio track, MusicAlbum album, IEnumerable<string> fields)
    {
        var tag = file.Tag;
        var changes = new List<FieldChange>();
        void Compare(string field, string inFile, string inJellyfin)
        {
            if (inJellyfin.Length > 0 && !string.Equals(inFile, inJellyfin, StringComparison.Ordinal))
            {
                changes.Add(new FieldChange { Field = field, InFile = inFile, InJellyfin = inJellyfin });
            }
        }

        foreach (var field in fields)
        {
            switch (field)
            {
                case TagFields.AlbumArtists:
                    Compare(field, TagFields.Join(tag.AlbumArtists), TagFields.Join(track.AlbumArtists));
                    break;
                case TagFields.Genres:
                    // Never copy an obviously bad genre (several joined into one, or only a number) into a file:
                    // fix it in Jellyfin first (the genre fixes and mapping do), and the file follows.
                    if (!track.Genres.Any(IsBadGenre))
                    {
                        Compare(field, TagFields.Join(tag.Genres), TagFields.Join(track.Genres));
                    }

                    break;
                case TagFields.Artists:
                    Compare(field, TagFields.Join(tag.Performers), TagFields.Join(track.Artists));
                    break;
                case TagFields.Album:
                    Compare(field, tag.Album ?? string.Empty, track.Album ?? string.Empty);
                    break;
                case TagFields.Title:
                    Compare(field, tag.Title ?? string.Empty, track.Name ?? string.Empty);
                    break;
                case TagFields.Year:
                    Compare(field, tag.Year == 0 ? string.Empty : tag.Year.ToString(CultureInfo.InvariantCulture),
                        track.ProductionYear?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                    break;
                case TagFields.Numbers:
                    Compare(field, Numbers(tag.Track, tag.Disc), Numbers(track.IndexNumber, track.ParentIndexNumber, tag.Disc));
                    break;
                case TagFields.Cover:
                    var cover = CoverPath(album);
                    if (cover is not null)
                    {
                        var current = tag.Pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover);
                        var mine = File.ReadAllBytes(cover);
                        var same = current is not null && current.Data.Data.AsSpan().SequenceEqual(mine);
                        if (!same)
                        {
                            changes.Add(new FieldChange
                            {
                                Field = field,
                                InFile = current is null ? "no front cover" : $"front cover, {current.Data.Count / 1024} KB",
                                InJellyfin = $"Jellyfin's cover, {mine.Length / 1024} KB",
                            });
                        }
                    }

                    break;
            }
        }

        return changes;
    }

    private static string Numbers(uint track, uint disc) =>
        track == 0 ? string.Empty : disc == 0 ? $"track {track}" : $"track {track}, disc {disc}";

    /// <summary>Jellyfin's numbers, keeping the file's disc number where Jellyfin has none.</summary>
    private static string Numbers(int? track, int? disc, uint fileDisc) =>
        track is null or <= 0 ? string.Empty : Numbers((uint)track.Value, disc is > 0 ? (uint)disc.Value : fileDisc);

    private static void Apply(TagLib.File file, Audio track, MusicAlbum album, string[] fields)
    {
        var tag = file.Tag;
        foreach (var field in fields)
        {
            switch (field)
            {
                case TagFields.AlbumArtists:
                    tag.AlbumArtists = [.. track.AlbumArtists];
                    break;
                case TagFields.Genres:
                    tag.Genres = [.. track.Genres];
                    break;
                case TagFields.Artists:
                    tag.Performers = [.. track.Artists];
                    break;
                case TagFields.Album:
                    tag.Album = track.Album;
                    break;
                case TagFields.Title:
                    tag.Title = track.Name;
                    break;
                case TagFields.Year:
                    tag.Year = (uint)track.ProductionYear!.Value;
                    break;
                case TagFields.Numbers:
                    tag.Track = (uint)track.IndexNumber!.Value;
                    if (track.ParentIndexNumber is > 0)
                    {
                        tag.Disc = (uint)track.ParentIndexNumber.Value;
                    }

                    break;
                case TagFields.Cover:
                    var path = CoverPath(album)!;
                    var picture = new TagLib.Picture(new TagLib.ByteVector(File.ReadAllBytes(path)))
                    {
                        Type = TagLib.PictureType.FrontCover,
                        MimeType = System.IO.Path.GetExtension(path).ToLowerInvariant() switch
                        {
                            ".png" => "image/png", ".webp" => "image/webp", ".gif" => "image/gif", ".bmp" => "image/bmp", _ => "image/jpeg",
                        },
                        Description = "Cover",
                    };
                    tag.Pictures = [picture, .. tag.Pictures.Where(p => p.Type != TagLib.PictureType.FrontCover)];
                    break;
            }
        }
    }

    private static string? CoverPath(MusicAlbum album)
    {
        var path = album.GetImagePath(ImageType.Primary, 0);
        return !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
    }

    /// <summary>Everything the check compares, before and after a write.</summary>
    internal static Dictionary<string, string> Snapshot(TagLib.File file)
    {
        var t = file.Tag;
        string Hash(TagLib.IPicture p) => $"{p.Type}:{p.MimeType}:{Convert.ToHexString(SHA256.HashData(p.Data.Data))[..16]}";
        var front = t.Pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover);
        var props = file.Properties;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Title"] = t.Title ?? string.Empty,
            ["Album"] = t.Album ?? string.Empty,
            ["Performers"] = TagFields.Join(t.Performers),
            ["AlbumArtists"] = TagFields.Join(t.AlbumArtists),
            ["Genres"] = TagFields.Join(t.Genres),
            ["Composers"] = TagFields.Join(t.Composers),
            ["Year"] = t.Year.ToString(CultureInfo.InvariantCulture),
            ["Track"] = $"{t.Track}/{t.TrackCount}",
            ["Disc"] = $"{t.Disc}/{t.DiscCount}",
            ["Comment"] = t.Comment ?? string.Empty,
            ["Lyrics"] = t.Lyrics ?? string.Empty,
            ["Copyright"] = t.Copyright ?? string.Empty,
            ["MusicBrainzTrackId"] = t.MusicBrainzTrackId ?? string.Empty,
            ["MusicBrainzReleaseId"] = t.MusicBrainzReleaseId ?? string.Empty,
            ["MusicBrainzArtistId"] = t.MusicBrainzArtistId ?? string.Empty,
            ["MusicBrainzReleaseArtistId"] = t.MusicBrainzReleaseArtistId ?? string.Empty,
            ["MusicBrainzReleaseGroupId"] = t.MusicBrainzReleaseGroupId ?? string.Empty,
            ["FrontCover"] = front is null ? string.Empty : Hash(front),
            ["OtherPictures"] = string.Join(",", t.Pictures.Where(p => p.Type != TagLib.PictureType.FrontCover).Select(Hash)),
            ["Duration"] = props is null ? string.Empty : ((long)props.Duration.TotalMilliseconds / 100).ToString(CultureInfo.InvariantCulture),
            ["Audio"] = props is null ? string.Empty : $"{props.AudioBitrate}/{props.AudioSampleRate}/{props.AudioChannels}",
        };
    }
}

using Jellyfin.Plugin.TaggerFin.Tagging;
using Jellyfin.Plugin.TaggerFin.Unify;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TaggerFin.Tasks;

/// <summary>Songs added since the last scan, so a scan started by them can look at just their albums.</summary>
public sealed class AddedSongs
{
    private readonly object _lock = new();
    private readonly HashSet<Guid> _songs = [];
    private bool _due;

    public void Add(Guid song)
    {
        lock (_lock)
        {
            _songs.Add(song);
        }
    }

    /// <summary>The next scan is for the added songs only.</summary>
    public void MarkDue()
    {
        lock (_lock)
        {
            _due = true;
        }
    }

    /// <summary>Takes the added songs; null if the scan was started some other way, and so covers everything.</summary>
    public IReadOnlyList<Guid>? Take()
    {
        lock (_lock)
        {
            IReadOnlyList<Guid>? songs = _due ? [.. _songs] : null;
            _due = false;
            _songs.Clear();
            return songs;
        }
    }
}

/// <summary>
/// Starts <see cref="ScanNewFilesTask"/> once songs have stopped arriving for a couple of minutes,
/// so a whole album (or a big import) is one scan.
/// </summary>
public sealed class ScanWhenMusicIsAdded : IHostedService, IDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(2);

    private readonly ILibraryManager _libraryManager;
    private readonly ITaskManager _taskManager;
    private readonly FileTagger _tagger;
    private readonly TagUnifier _unifier;
    private readonly AddedSongs _added;
    private readonly ILogger<ScanWhenMusicIsAdded> _logger;
    private readonly Timer _timer;

    public ScanWhenMusicIsAdded(ILibraryManager libraryManager, ITaskManager taskManager, FileTagger tagger, TagUnifier unifier, AddedSongs added, ILogger<ScanWhenMusicIsAdded> logger)
    {
        _libraryManager = libraryManager;
        _taskManager = taskManager;
        _tagger = tagger;
        _unifier = unifier;
        _added = added;
        _logger = logger;
        _timer = new Timer(_ => Start());
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItemAdded;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemAdded;
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        return Task.CompletedTask;
    }

    public void Dispose() => _timer.Dispose();

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        // Songs only: not audiobooks, and not theme songs of films and shows.
        if (e.Item is Audio and not AudioBook && e.Item.ExtraType is null
            && Plugin.Instance?.Configuration.ScanAddedMusic == true)
        {
            _added.Add(e.Item.Id);
            _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Running or waiting: marking the added songs then would narrow that scan, maybe the nightly one, to just them.</summary>
    private bool ScanTaskIsGoing() =>
        _taskManager.ScheduledTasks.Any(t => t.ScheduledTask is ScanNewFilesTask && t.State != TaskState.Idle);

    private void Start()
    {
        // An exception that leaves a timer takes the whole server down.
        try
        {
            // While a library scan, another scan or a run is going, more may still come: look again later.
            if (_libraryManager.IsScanRunning || _tagger.IsScanning || _unifier.IsRunning || ScanTaskIsGoing())
            {
                _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
                return;
            }

            _added.MarkDue();
            _taskManager.QueueIfNotRunning<ScanNewFilesTask>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TaggerFin could not start the scan of added music; the nightly scan will cover it");
        }
    }
}

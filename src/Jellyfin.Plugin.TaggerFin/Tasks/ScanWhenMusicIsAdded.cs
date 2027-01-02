using Jellyfin.Plugin.TaggerFin.Tagging;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.TaggerFin.Tasks;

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
    private readonly Timer _timer;

    public ScanWhenMusicIsAdded(ILibraryManager libraryManager, ITaskManager taskManager, FileTagger tagger)
    {
        _libraryManager = libraryManager;
        _taskManager = taskManager;
        _tagger = tagger;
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
            _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
        }
    }

    private void Start()
    {
        if (_tagger.IsRunning)
        {
            // A scan or batch already going may have passed the new albums: try again after it.
            _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
            return;
        }

        _taskManager.QueueIfNotRunning<ScanNewFilesTask>();
    }
}

using Jellyfin.Plugin.TaggerFin.Tagging;
using Jellyfin.Plugin.TaggerFin.Unify;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.TaggerFin.Tasks;

/// <summary>
/// Dashboard › Scheduled Tasks › Library › "TaggerFin: scan new music files". Every night, and (through
/// <see cref="ScanWhenMusicIsAdded"/>) after music is added. Read only.
/// </summary>
public class ScanNewFilesTask : IScheduledTask
{
    private static readonly TimeSpan BusyCheck = TimeSpan.FromSeconds(15);

    private readonly FileTagger _tagger;
    private readonly TagUnifier _unifier;
    private readonly ILibraryManager _libraryManager;
    private readonly AddedSongs _added;

    public ScanNewFilesTask(FileTagger tagger, TagUnifier unifier, ILibraryManager libraryManager, AddedSongs added)
    {
        _added = added;
        _tagger = tagger;
        _unifier = unifier;
        _libraryManager = libraryManager;
    }

    public string Name => "TaggerFin: scan new music files";

    public string Key => "TaggerFinScanNewFiles";

    public string Description =>
        "Reads the tags of music files that are new or changed, and finds which albums need unify and which need tags. Changes nothing.";

    public string Category => "Library";

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // A library scan, and the TaggerFin run after it, still change what the files are compared with.
        while (_libraryManager.IsScanRunning || _unifier.IsRunning)
        {
            await Task.Delay(BusyCheck, cancellationToken).ConfigureAwait(false);
        }

        // Started by added songs: just their albums. At night (or by hand): everything new or changed.
        await _tagger.ScanNewAsync(_unifier.CheckAsync, _added.Take(), progress, cancellationToken).ConfigureAwait(false);
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(3).Ticks },
    ];
}

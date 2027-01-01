using Jellyfin.Plugin.TaggerFin.Unify;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.TaggerFin.Tasks;

/// <summary>Dashboard › Scheduled Tasks › Library › "TaggerFin: unify artist names".</summary>
public class UnifyArtistsTask : IScheduledTask
{
    private readonly TagUnifier _unifier;

    public UnifyArtistsTask(TagUnifier unifier)
    {
        _unifier = unifier;
    }

    public string Name => "TaggerFin: unify artist names";

    public string Key => "TaggerFinRun";

    public string Description =>
        "Gives every artist credit the artist's MusicBrainz name. In dry run (the default) it only writes a report.";

    public string Category => "Library";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        _unifier.RunAsync(progress, cancellationToken);

    // Runs after every library scan through UnifyAfterScan; no timer by default.
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [];
}

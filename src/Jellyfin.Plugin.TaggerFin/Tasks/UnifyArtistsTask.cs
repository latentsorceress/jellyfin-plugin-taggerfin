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
        "Gives every album artist one name and tidies genres in Jellyfin. In dry run (the default) it changes only newly added albums, if that setting is on.";

    public string Category => "Library";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        _unifier.RunAsync(progress, cancellationToken);

    // Runs after every library scan through UnifyAfterScan; no timer by default.
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [];
}

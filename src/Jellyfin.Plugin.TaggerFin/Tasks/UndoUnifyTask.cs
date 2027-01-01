using Jellyfin.Plugin.TaggerFin.Unify;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.TaggerFin.Tasks;

/// <summary>Puts back what the last real run changed, and switches dry run back on.</summary>
public class UndoUnifyTask : IScheduledTask
{
    private readonly TagUnifier _unifier;

    public UndoUnifyTask(TagUnifier unifier)
    {
        _unifier = unifier;
    }

    public string Name => "Undo last TaggerFin run";

    public string Key => "TaggerFinUndo";

    public string Description =>
        "Restores the artist names and genres the last real TaggerFin run changed, and turns dry run back on.";

    public string Category => "Library";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        _unifier.UndoLastRunAsync(progress, cancellationToken);

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [];
}

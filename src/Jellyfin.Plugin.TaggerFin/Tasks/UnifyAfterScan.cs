using Jellyfin.Plugin.TaggerFin.Unify;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.TaggerFin.Tasks;

/// <summary>
/// Re-applies the unification at the end of each library scan, since a scan reads the
/// files' own tags back in and can bring old spellings back.
/// </summary>
public class UnifyAfterScan : ILibraryPostScanTask
{
    private readonly TagUnifier _unifier;

    public UnifyAfterScan(TagUnifier unifier)
    {
        _unifier = unifier;
    }

    public Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (Plugin.Instance?.Configuration.RunAfterLibraryScan != true)
        {
            return Task.CompletedTask;
        }

        return _unifier.RunAsync(progress, cancellationToken);
    }
}

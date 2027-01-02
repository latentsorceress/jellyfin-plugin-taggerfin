using Jellyfin.Plugin.TaggerFin.MusicBrainz;
using Jellyfin.Plugin.TaggerFin.Unify;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.TaggerFin;

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<MusicBrainzClient>();
        serviceCollection.AddSingleton<Discogs.DiscogsClient>();
        serviceCollection.AddSingleton<ActionLog>();
        serviceCollection.AddSingleton<TagUnifier>();
        serviceCollection.AddSingleton<Tagging.FileTagger>();
        serviceCollection.AddSingleton<Tasks.AddedSongs>();
        serviceCollection.AddHostedService<Tasks.ScanWhenMusicIsAdded>();
    }
}

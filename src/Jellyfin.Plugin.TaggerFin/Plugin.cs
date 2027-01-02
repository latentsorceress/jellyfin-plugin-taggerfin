using System.Globalization;
using Jellyfin.Plugin.TaggerFin.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.TaggerFin;

/// <summary>
/// TaggerFin: gives every album artist one name, tidies genres, and can copy the result into the music files.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    private readonly object _changing = new();

    public static readonly Guid PluginId = Guid.Parse("731592f0-6ec6-407b-a725-2550019fde9a");

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "TaggerFin";

    public override Guid Id => PluginId;

    public override string Description =>
        "One name per album artist, tidy genres, and music file tags to match.";

    /// <summary>
    /// Changes the settings as they are now and saves them. Everything that runs for a while must use this
    /// rather than keep a settings object: saving the settings page replaces that object. Lists are
    /// replaced, never edited in place, since others may be reading them.
    /// </summary>
    public void Change(Action<PluginConfiguration> change)
    {
        lock (_changing)
        {
            change(Configuration);
            SaveConfiguration();
        }
    }

    /// <summary>Saving the settings page sends everything back; what runs keep here stays as it is now.</summary>
    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        lock (_changing)
        {
            if (configuration is PluginConfiguration sent)
            {
                sent.WrittenAlbums = Configuration.WrittenAlbums;
                sent.NewAlbumsSinceUtc = Configuration.NewAlbumsSinceUtc;
                sent.LastRunReport = Configuration.LastRunReport;
            }

            base.UpdateConfiguration(configuration);
        }
    }

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}.Configuration.configPage.html",
                    GetType().Namespace),
                // Listed in the dashboard's side menu, like Streamyfin and WaybackFin.
                EnableInMainMenu = true,
                DisplayName = Name,
                MenuSection = "server",
                MenuIcon = "library_music",
            },
        ];
    }
}

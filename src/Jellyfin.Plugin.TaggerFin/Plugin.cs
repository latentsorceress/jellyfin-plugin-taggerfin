using System.Globalization;
using Jellyfin.Plugin.TaggerFin.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.TaggerFin;

/// <summary>
/// TaggerFin: gives every artist credit in the music library the artist's
/// canonical MusicBrainz name, so per-release spellings collapse into one artist.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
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
        "Unifies artist names from MusicBrainz so the artist's own metadata overrides per-album credits.";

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

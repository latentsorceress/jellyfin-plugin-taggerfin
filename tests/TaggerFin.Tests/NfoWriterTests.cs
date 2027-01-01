using Jellyfin.Plugin.TaggerFin.Unify;
using Xunit;

namespace TaggerFin.Tests;

public class NfoWriterTests
{
    private const string Beets = """
        <?xml version="1.0" encoding="utf-8" standalone="yes"?>
        <album>
          <title>Asylon</title>
          <musicbrainzalbumid>2ed03d93</musicbrainzalbumid>
          <artistdesc />
          <label>Prosthetic Records</label>
        </album>
        """;

    [Fact]
    public void AddsAlbumArtistAfterTitleAndKeepsTheRest()
    {
        var x = NfoWriter.Update(Beets, ["Neuraxis"], null)!;
        Assert.Contains("<albumartist>Neuraxis</albumartist>", x);
        Assert.True(x.IndexOf("<title>", StringComparison.Ordinal) < x.IndexOf("<albumartist>", StringComparison.Ordinal));
        Assert.Contains("<label>Prosthetic Records</label>", x);
        Assert.Contains("<musicbrainzalbumid>2ed03d93</musicbrainzalbumid>", x);
        Assert.DoesNotContain("<genre>", x);
    }

    [Fact]
    public void ReplacesOldValuesAndIsStable()
    {
        var once = NfoWriter.Update(Beets.Replace("<label>", "<albumartist>Hed PE</albumartist><albumartist>x</albumartist><genre>Metal</genre><label>"), ["(hed) p.e."], ["Nu Metal", "Rap Metal"])!;
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(once, "<albumartist>"));
        Assert.Contains("<albumartist>(hed) p.e.</albumartist>", once);
        Assert.DoesNotContain("<genre>Metal</genre>", once);
        Assert.Contains("<genre>Rap Metal</genre>", once);
        Assert.Null(NfoWriter.Update(once, ["(hed) p.e."], ["Nu Metal", "Rap Metal"]));
    }

    [Fact]
    public void NullLeavesFieldAlone() => Assert.Null(NfoWriter.Update(Beets, null, null));
}

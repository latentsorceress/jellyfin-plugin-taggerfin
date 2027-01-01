using Jellyfin.Plugin.TaggerFin.Api;
using Xunit;

namespace TaggerFin.Tests;

public class TagFilterTests
{
    private static readonly TagAlbum Album = new()
    {
        AlbumArtist = "Soilwork", Year = 2003, Genres = ["Death Metal", "Metal"], DifferIn = ["Genres"], Nfo = "differs",
    };

    [Theory]
    [InlineData("", true)]
    [InlineData("{}", true)]
    [InlineData("""{"Artists":["soilwork","Eminem"]}""", true)]
    [InlineData("""{"Artists":["Eminem"]}""", false)]
    [InlineData("""{"Genres":["Pop","metal"],"Decades":[2000]}""", true)]
    [InlineData("""{"Genres":["Metal"],"Decades":[1990]}""", false)]
    [InlineData("""{"Fields":["Genres"],"Nfo":["differs","none"]}""", true)]
    [InlineData("""{"Fields":["AlbumArtists"]}""", false)]
    public void TicksWidenAGroupAndGroupsNarrow(string json, bool expected) =>
        Assert.Equal(expected, TagFilter.Parse(json)!.Matches(Album));

    [Fact]
    public void BadJsonIsRefused() => Assert.Null(TagFilter.Parse("{nope"));

    [Fact]
    public void NoYearIsItsOwnDecade() => Assert.True(TagFilter.Parse("""{"Decades":[0]}""")!.Matches(new TagAlbum()));
}

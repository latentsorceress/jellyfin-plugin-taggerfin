using Jellyfin.Plugin.TaggerFin.Unify;
using Xunit;

namespace TaggerFin.Tests;

public class PlaceholderTests
{
    [Theory]
    [InlineData("[unknown]")]
    [InlineData("[no artist]")]
    [InlineData("[anonymous]")]
    [InlineData("Unknown Artist")]
    [InlineData("unknown")]
    [InlineData("")]
    [InlineData("  ")]
    public void PlaceholderArtists(string name) => Assert.True(Placeholders.IsArtist(name));

    [Theory]
    [InlineData("Various Artists")]
    [InlineData("(həd) p.e.")]
    [InlineData("The Unknown")]
    [InlineData("98°")]
    public void RealArtists(string name) => Assert.False(Placeholders.IsArtist(name));

    [Fact]
    public void Genres()
    {
        Assert.True(Placeholders.AreAllGenres(["Unknown"]));
        Assert.True(Placeholders.AreAllGenres(["Other", "unknown genre"]));
        Assert.True(Placeholders.AreAllGenres([]));
        Assert.False(Placeholders.AreAllGenres(["Unknown", "Nu Metal"]));
    }
}

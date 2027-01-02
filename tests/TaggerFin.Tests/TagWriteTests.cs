using Jellyfin.Plugin.TaggerFin.Tagging;
using Xunit;

namespace TaggerFin.Tests;

public class TagFieldTests
{
    [Fact]
    public void NamesAndGenresAlwaysWritesBoth() =>
        Assert.Equal([TagFields.AlbumArtists, TagFields.Genres], TagFields.Allowed(TagFields.ProcessNamesGenres, ["Cover"]));

    [Fact]
    public void OtherOnlyWritesItsOwnAskedFields()
    {
        Assert.Equal([TagFields.Artists, TagFields.Cover], TagFields.Allowed(TagFields.ProcessOther, ["cover", "Artists", "AlbumArtists"]));
        Assert.Empty(TagFields.Allowed("Bogus", ["Artists"]));
    }

    [Fact]
    public void UnexpectedChangesIgnoreWrittenFields()
    {
        var before = new Dictionary<string, string> { ["AlbumArtists"] = "a", ["Title"] = "t", ["FrontCover"] = "x" };
        var after = new Dictionary<string, string> { ["AlbumArtists"] = "b", ["Title"] = "t", ["FrontCover"] = "y" };
        Assert.Equal(["FrontCover"], TagFields.UnexpectedChanges(before, after, [TagFields.AlbumArtists, TagFields.Genres]));
        Assert.Empty(TagFields.UnexpectedChanges(before, after, [TagFields.AlbumArtists, TagFields.Cover]));
    }
}

public class NeedsScanTests
{
    private static readonly DateTime Read = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static AlbumScan Scan(bool files = true) => new() { Scanned = Read.ToLocalTime(), FilesScanned = files, Files = 2 };

    [Fact]
    public void NewAlbumsAreRead()
    {
        Assert.True(FileTagger.NeedsScan(null, [Read.AddDays(-1)]));
        Assert.True(FileTagger.NeedsScan(Scan(files: false), [Read.AddDays(-1), Read.AddDays(-1)]));
    }

    [Fact]
    public void UnchangedAlbumsAreNotReadAgain() =>
        Assert.False(FileTagger.NeedsScan(Scan(), [Read.AddMinutes(-1), Read.AddDays(-9)]));

    [Fact]
    public void AddedRemovedOrChangedSongsAreRead()
    {
        Assert.True(FileTagger.NeedsScan(Scan(), [Read.AddDays(-1), Read.AddDays(-1), Read.AddDays(-1)]));
        Assert.True(FileTagger.NeedsScan(Scan(), [Read.AddDays(-1)]));
        Assert.True(FileTagger.NeedsScan(Scan(), [Read.AddDays(-1), Read.AddMinutes(1)]));
    }
}

/// <summary>Round trips on real files, when TAGGERFIN_SAMPLES names a folder of copies (never originals).</summary>
public class TagWriteTests
{
    public static IEnumerable<object[]> Samples()
    {
        var dir = Environment.GetEnvironmentVariable("TAGGERFIN_SAMPLES");
        var files = dir is not null && Directory.Exists(dir) ? Directory.GetFiles(dir, "sample.*") : [];
        return files.Length == 0 ? [["none"]] : files.Select(f => new object[] { f });
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void WritingNamesAndGenresChangesNothingElse(string sample)
    {
        if (sample == "none")
        {
            return;
        }

        var path = Path.Combine(Path.GetTempPath(), "tb-" + Path.GetFileName(sample));
        File.Copy(sample, path, true);
        Dictionary<string, string> before;
        using (var f = TagLib.File.Create(path))
        {
            before = FileTagger.Snapshot(f);
            f.Tag.AlbumArtists = ["(hed) p.e."];
            f.Tag.Genres = ["Nu Metal", "Rap Metal"];
            f.Save();
        }

        using (var f = TagLib.File.Create(path))
        {
            var after = FileTagger.Snapshot(f);
            Assert.Equal("(hed) p.e.", TagFields.Join(f.Tag.AlbumArtists));
            Assert.Equal("Nu Metal; Rap Metal", TagFields.Join(f.Tag.Genres));
            Assert.Empty(TagFields.UnexpectedChanges(before, after, [TagFields.AlbumArtists, TagFields.Genres]));
        }

        File.Delete(path);
    }
}

public class DiscogsTests
{
    [Fact]
    public void LinksAndNames()
    {
        Assert.Equal("12345", Jellyfin.Plugin.TaggerFin.MusicBrainz.MusicBrainzClient.DiscogsIdFromUrl("https://www.discogs.com/artist/12345-Arch-Enemy"));
        Assert.Null(Jellyfin.Plugin.TaggerFin.MusicBrainz.MusicBrainzClient.DiscogsIdFromUrl("https://www.discogs.com/label/1"));
        Assert.Equal("Ghost", Jellyfin.Plugin.TaggerFin.Discogs.DiscogsClient.StripNumber("Ghost (2)"));
        Assert.Equal("Sunn O)))", Jellyfin.Plugin.TaggerFin.Discogs.DiscogsClient.StripNumber("Sunn O)))"));
    }
}

public class BadGenreGuardTests
{
    [Theory]
    [InlineData("Rock;Pop", true)]
    [InlineData("17", true)]
    [InlineData("(17)", true)]
    [InlineData("R&B", false)]
    [InlineData("Folk, World, & Country", false)]
    [InlineData("Metal", false)]
    public void Bad(string genre, bool bad) => Assert.Equal(bad, Jellyfin.Plugin.TaggerFin.Tagging.FileTagger.IsBadGenre(genre));
}

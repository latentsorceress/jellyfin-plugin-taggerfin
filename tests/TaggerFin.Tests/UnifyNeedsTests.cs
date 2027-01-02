using Jellyfin.Plugin.TaggerFin.Unify;
using Xunit;

namespace TaggerFin.Tests;

public class UnifyNeedsTests
{
    private const string Names = UnifyNeeds.AlbumArtists;
    private const string Genres = UnifyNeeds.Genres;
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private readonly UnifyNeeds _needs = new() { Albums = { [A] = [Names, Genres], [B] = [Genres] } };

    [Fact]
    public void AScanReplacesEverything()
    {
        _needs.Update([Names, Genres], [(B, Names), (B, Names)], []);
        Assert.Equal([Names], Assert.Single(_needs.Albums).Value);
        Assert.True(_needs.Albums.ContainsKey(B));
    }

    [Fact]
    public void ApplyingOnePageLeavesTheOther()
    {
        _needs.Update([Genres], [(A, Genres), (B, Genres)], [(A, Genres), (B, Genres)]);
        Assert.Equal([Names], Assert.Single(_needs.Albums).Value);
    }

    [Fact]
    public void ALimitedRunOnlyTakesOffWhatItApplied()
    {
        _needs.Update([], [(B, Genres)], [(B, Genres)]);
        Assert.Equal([Names, Genres], Assert.Single(_needs.Albums).Value);
    }

    [Fact]
    public void ACheckOfNewAlbumsLeavesTheRest()
    {
        var added = Guid.NewGuid();
        _needs.Update([Names, Genres], [(added, Names)], [], new HashSet<Guid> { added, B });
        Assert.Equal([Names, Genres], _needs.Albums[A]);
        Assert.Equal([Names], _needs.Albums[added]);
        Assert.False(_needs.Albums.ContainsKey(B));
    }

    [Fact]
    public void AddedSongsAreOnlyTakenByTheScanTheyStarted()
    {
        var songs = new Jellyfin.Plugin.TaggerFin.Tasks.AddedSongs();
        songs.Add(A);
        Assert.Null(songs.Take()); // the nightly scan covers it
        songs.Add(B);
        songs.MarkDue();
        Assert.Equal([B], songs.Take()!);
        Assert.Null(songs.Take());
    }
}

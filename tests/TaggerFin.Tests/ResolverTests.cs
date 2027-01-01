using Jellyfin.Plugin.TaggerFin.Unify;
using Xunit;

namespace TaggerFin.Tests;

public class ResolverTests
{
    private const string Hed = "19516266-e5d9-4774-b749-812bb76a6559";
    private const string CooperBand = "4d7928cd-7ed2-4282-8c29-c0c9f966f1bd";
    private const string CooperSinger = "ee58c59f-8e7f-4430-b8ca-236c4d3745ae";

    private static ArtistResolver Make(bool aliases = true, string manual = "") => new(
        [
            new CanonicalArtist(Hed, "(həd) p.e.", ["(hed) Planet Earth", "Hed PE", "(Hed) P.E."]),
            new CanonicalArtist(CooperBand, "Alice Cooper", []),
            new CanonicalArtist(CooperSinger, "Alice Cooper", []),
        ],
        [("(hed) pe", Hed)],
        ArtistResolver.ParseManualRules(manual),
        aliases);

    [Theory]
    [InlineData("(hed) pe")]
    [InlineData("(HED) P.E.")]
    [InlineData("Hed PE")]
    [InlineData("(hed) Planet Earth")]
    [InlineData("(Həd) Pe")]
    [InlineData("(h\u04D9d) PLANET EARTH")]
    [InlineData("Hed(pe)")]
    public void HedVariantsBecomeOneName(string variant)
    {
        Assert.Equal("(həd) p.e.", Make().Resolve(variant).Canonical);
    }

    [Fact]
    public void AliasMatchingCanBeTurnedOff()
    {
        Assert.Null(Make(aliases: false).Resolve("(hed) Planet Earth").Canonical);
        Assert.Equal("(həd) p.e.", Make(aliases: false).Resolve("Hed P.E.").Canonical);
    }

    [Fact]
    public void SharedNamesAreLeftAloneWithoutAnId()
    {
        Assert.Null(Make().Resolve("alice cooper").Canonical);
        Assert.Equal("Alice Cooper", Make().Resolve("alice cooper", CooperSinger).Canonical);
    }

    [Fact]
    public void IdWinsOverName()
    {
        var r = Make().Resolve("Some Typo", Hed);
        Assert.Equal("(həd) p.e.", r.Canonical);
        Assert.Equal(ResolveSource.MusicBrainzId, r.Source);
    }

    [Fact]
    public void ManualRulesWin()
    {
        var r = Make(manual: "# comment\nhed pe => HED PE (manual)\n").Resolve("(hed) p.e.", Hed);
        Assert.Equal("HED PE (manual)", r.Canonical);
    }

    [Fact]
    public void OneMistaggedAlbumDoesNotSpread()
    {
        const string Uematsu = "a4b8e1d4-0000-0000-0000-000000000001";
        const string ConTiki = "a4b8e1d4-0000-0000-0000-000000000002";
        var r = new ArtistResolver(
            [new CanonicalArtist(Uematsu, "植松伸夫", ["Nobuo Uematsu"]), new CanonicalArtist(ConTiki, "植松伸夫 conTIKI", [])],
            [("Nobuo Uematsu", ConTiki)],
            [],
            useAliases: false);
        Assert.Null(r.Resolve("Nobuo Uematsu").Canonical);
        Assert.Equal("植松伸夫 conTIKI", r.Resolve("Nobuo Uematsu", ConTiki).Canonical);
    }

    [Fact]
    public void RulesCoverTheWholeArtist()
    {
        const string TarjaId = "a4b8e1d4-0000-0000-0000-00000000000a";
        var r = new ArtistResolver(
            [new CanonicalArtist(TarjaId, "Tarja", ["Tarja Turunen"])],
            [],
            [("Tarja Turunen", "Tarja Turunen")],
            useAliases: true);
        Assert.Equal("Tarja Turunen", r.Resolve("Tarja").Canonical);
        Assert.Equal("Tarja Turunen", r.Resolve("Tarja Turunen").Canonical);
        Assert.Equal("Tarja Turunen", r.Resolve("whatever the tag says", TarjaId).Canonical);
        Assert.Equal(ResolveSource.Manual, r.Resolve("Tarja").Source);
    }

    [Fact]
    public void RuleCanReverseMusicBrainzCase()
    {
        const string Charli = "a4b8e1d4-0000-0000-0000-00000000000c";
        var r = new ArtistResolver([new CanonicalArtist(Charli, "Charli xcx", [])], [], [("Charli XCX", "Charli XCX")], true);
        Assert.Equal("Charli XCX", r.Resolve("Charli xcx", Charli).Canonical);
        Assert.Equal("Charli XCX", r.Resolve("charli xcx").Canonical);
    }

    [Fact]
    public void UnknownNamesStay()
    {
        Assert.Null(Make().Resolve("Dope").Canonical);
    }

    [Theory]
    [InlineData("The Beatles", "beatles")]
    [InlineData("Beatles", "beatles")]
    [InlineData("The The", "thethe")]
    [InlineData("Simon & Garfunkel", "simonandgarfunkel")]
    [InlineData("Simon and Garfunkel", "simonandgarfunkel")]
    [InlineData("Björk", "bjork")]
    [InlineData("98°", "98")]
    [InlineData("   ", "")]
    public void Keys(string name, string key)
    {
        Assert.Equal(key, NameNormalizer.Key(name));
    }
}

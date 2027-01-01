using Jellyfin.Plugin.TaggerFin.Unify;
using Xunit;

namespace TaggerFin.Tests;

public class GenreMapTests
{
    private const string Map = """
        # notes are fine
        metal => Metal
        hip hop, hiphop => Hip-Hop
        melodic, death, black, thrash, doom => +Metal
        grunge, alternative => +Rock
        """;

    [Fact]
    public void RenamesInAnyCase() =>
        Assert.Equal(["Metal", "Hip-Hop"], new GenreMap(Map, false).Apply(["METAL", "hiphop"]));

    [Fact]
    public void TopTakesTheFirstTwoAndWhatTheMapAdds()
    {
        var m = new GenreMap(Map, true);
        Assert.Equal(["Metalcore", "Deathcore"], m.Top(["metalcore", "deathcore", "melodic metalcore"], 2));
        Assert.Equal(["Melodic Death Metal", "Death Metal", "Metal"], m.Top(["melodic death metal", "death metal", "rock"], 2));
    }

    [Fact]
    public void TopSkipsPlaceholdersAndMergedGenres()
    {
        var m = new GenreMap(Map, true);
        Assert.Equal(["Hip-Hop", "Pop Rap"], m.Top(["hip hop", "hiphop", "other", "pop rap", "rap"], 2));
        Assert.Equal(["Classical"], m.Top(["classical"], 2));
        Assert.Empty(m.Top([], 2));
    }

    [Fact]
    public void AddsByWholeWord()
    {
        var m = new GenreMap(Map, true);
        Assert.Equal(["Melodic Death Metal", "Metal"], m.Apply(["melodic death metal"]));
        Assert.Equal(["Post-Grunge", "Rock"], m.Apply(["post-grunge"]));
        Assert.Equal(["Alternative Rock", "Rock"], m.Apply(["Alternative Rock"]));
        Assert.Equal(["Deathcore"], m.Apply(["Deathcore"]));
    }

    [Fact]
    public void NoDuplicatesAndCapitalisingKeepsMixedCase()
    {
        var m = new GenreMap(Map, true);
        Assert.Equal(["Metal", "Death Metal"], m.Apply(["metal", "Metal", "death metal"]));
        Assert.Equal(["J-Pop", "EBM"], m.Apply(["J-Pop", "EBM"]));
        Assert.Equal("Rock 'n' Roll", GenreMap.Capitalise("rock 'n' roll"));
    }

    [Fact]
    public void ProblemsHaveLineNumbers()
    {
        var p = GenreMap.Problems("metal => Metal\nno arrow\n => +Rock\nx =>\nMETAL => Heavy");
        Assert.Equal([2, 3, 4, 5], p.Select(x => x.Line));
        Assert.Empty(GenreMap.Problems(Map));
    }
}

public class GenreFixTests
{
    [Fact]
    public void SplitsJoinedAndFixesNumbers()
    {
        var m = new GenreMap("metal => Metal", capitalise: true, splitJoined: true, fixNumbers: true);
        Assert.Equal(["Rock", "Metal", "Pop"], m.Apply(["Rock; metal|Pop"]));
        Assert.Equal(["Rock", "Death Metal"], m.Apply(["(17)", "22", "999"]));
        Assert.Equal(["R&B", "Folk, World, & Country"], m.Apply(["R&B", "Folk, World, & Country"]));
    }

    [Fact]
    public void FixesAreOffUnlessAsked() =>
        Assert.Equal(["Rock; Metal", "17"], new GenreMap(null, false).Apply(["Rock; Metal", "17"]));

    [Fact]
    public void FlagsObviouslyBadGenres()
    {
        string[] all = ["Metal", "metal", "17", "Rock; Pop", "Rock"];
        Assert.Contains("only a number (old ID3 code for Rock)", GenreMap.Flags("17", all));
        Assert.Contains("several genres in one (split on ; or |)", GenreMap.Flags("Rock; Pop", all));
        Assert.Contains("also spelled \"metal\"", GenreMap.Flags("Metal", all));
        Assert.Empty(GenreMap.Flags("Rock", all));
    }
}

public class LookAlikeTests
{
    [Fact]
    public void FindsSameAndNearButNotShortOrNumbered()
    {
        var g = Jellyfin.Plugin.TaggerFin.Unify.LookAlikes.Find(
        [
            ("Charli XCX", 3), ("Charli xcx", 2), ("Static-X", 5), ("Static‐X", 4),
            ("Sabaton", 9), ("Sabbaton", 1), ("Ghost", 4), ("Host", 1), ("blink-182", 6), ("blink-183", 1),
        ]);
        Assert.Contains(g, x => x.Kind == "same" && x.Names[0].Name == "Charli XCX" && x.Names.Count == 2);
        Assert.Contains(g, x => x.Kind == "same" && x.Names.Any(n => n.Name == "Static-X"));
        Assert.Contains(g, x => x.Kind == "near" && x.Names[0].Name == "Sabaton");
        Assert.DoesNotContain(g, x => x.Names.Any(n => n.Name == "Ghost"));
        Assert.DoesNotContain(g, x => x.Names.Any(n => n.Name == "blink-183"));
    }
}

using Jellyfin.Plugin.TaggerFin.Unify;
using Xunit;

namespace TaggerFin.Tests;

public class RuleTextTests
{
    private const string Start = "# my rules\nTarja Turunen => Tarja\n\n# keep\nhed pe => (hed) p.e.";

    [Fact]
    public void AddAppends()
    {
        var t = RuleText.Upsert(Start, "Capture the Crown", "Capture the Crown");
        Assert.EndsWith("hed pe => (hed) p.e.\nCapture the Crown => Capture the Crown", t);
        Assert.StartsWith("# my rules\n", t);
    }

    [Fact]
    public void SameNamesReplaceInPlace()
    {
        var t = RuleText.Upsert(Start, "TARJA TURUNEN", "Tarja Turunen");
        Assert.Equal("# my rules\nTARJA TURUNEN => Tarja Turunen\n\n# keep\nhed pe => (hed) p.e.", t);
    }

    [Fact]
    public void EditCanChangeTheLeftSide()
    {
        var t = RuleText.Upsert(Start, "Tarja", "Tarja Turunen", replacing: "Tarja Turunen");
        Assert.Single(RuleText.List(t), r => r.Variant == "Tarja");
        Assert.DoesNotContain(RuleText.List(t), r => r.Variant == "Tarja Turunen");
    }

    [Fact]
    public void RemoveKeepsComments()
    {
        var t = RuleText.Remove(Start, "(HED) P.E.");
        Assert.Equal("# my rules\nTarja Turunen => Tarja\n\n# keep", t);
    }

    [Fact]
    public void NamesCannotBreakTheFormat()
    {
        var t = RuleText.Upsert("", "a => b\nc", "d");
        Assert.Single(RuleText.List(t));
        Assert.Throws<ArgumentException>(() => RuleText.Upsert("", "x", "  "));
    }

    [Fact]
    public void ListShowsKeys()
    {
        Assert.Equal(["tarjaturunen", "hedpe"], RuleText.List(Start).Select(r => r.Key));
    }

    [Fact]
    public void ProblemsHaveLineNumbers()
    {
        var p = RuleText.Problems("# ok\nTarja => Tarja\n\nno arrow here\n => x\ny =>\nTARJA => T");
        Assert.Equal([4, 5, 6, 7], p.Select(x => x.Line));
        Assert.Contains("line 2", p[3].Message);
        Assert.Empty(RuleText.Problems(Start));
    }
}

using System.Net;
using System.Xml;
using Jellyfin.Plugin.TaggerFin.Discogs;
using Jellyfin.Plugin.TaggerFin.Tagging;
using Jellyfin.Plugin.TaggerFin.Unify;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.TaggerFin.Tests;

public sealed class SafetyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("taggerfin-tests").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void AnNfoCannotPullInAnotherFile()
    {
        var secret = Path.Combine(_dir, "secret.txt");
        File.WriteAllText(secret, "secret");
        var xml = $"<!DOCTYPE album [<!ENTITY x SYSTEM \"file://{secret}\">]><album><title>&x;</title></album>";

        Assert.Throws<XmlException>(() => NfoWriter.Update(xml, ["Artist"], null));
    }

    [Fact]
    public void AHalfWrittenFileReadsAsMissing()
    {
        var path = Path.Combine(_dir, "batch.json");
        File.WriteAllText(path, "{\"Id\":\"2027");

        Assert.Null(SafeFile.ReadJson<TagBatch>(path));
        Assert.Null(SafeFile.ReadJson<TagBatch>(path + "-none"));
    }

    [Fact]
    public void WritingReplacesTheFileAndLeavesNothingBehind()
    {
        var path = Path.Combine(_dir, "new", "scan.json");
        SafeFile.Write(path, "one");
        SafeFile.Write(path, "two");

        Assert.Equal("two", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Theory]
    [InlineData("/music/A/album.nfo", "/b/music/A/album.nfo")]
    [InlineData("C:/Music/A/album.nfo", "/b/C/Music/A/album.nfo")]
    public void BackupsStayInsideTheBackupFolder(string file, string copy)
    {
        Assert.Equal(copy, SafeFile.CopyPath("/b", file));
        Assert.Equal(file, SafeFile.OriginalPath("/b", copy, windows: file[1] == ':'));
    }

    [Theory]
    [InlineData("{\"Genres\":null}")]
    [InlineData("null")]
    [InlineData("[")]
    public void ABrokenFilterIsRefused(string json) => Assert.Null(Api.TagFilter.Parse(json));

    [Fact]
    public void AFileDifferingInTwoFieldsCountsOnce()
    {
        var scan = new AlbumScan { Files = 3, OtherFields = 3, ByField = { ["Title"] = 3, ["Year"] = 2 } };
        Assert.Equal(3, scan.Differing(TagFields.ProcessOther));

        scan.OtherFields = null; // saved by an older version
        Assert.Equal(3, scan.Differing(TagFields.ProcessOther));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATimeoutOrAWebPageInsteadOfJsonIsNoAnswer(bool timeout)
    {
        var client = new DiscogsClient(new Factory(timeout), NullLogger<DiscogsClient>.Instance);

        Assert.Null(await client.SearchAsync("Ghost", "token", 0, CancellationToken.None));
    }

    private sealed class Factory(bool timeout) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => timeout
            ? throw new TaskCanceledException("timed out")
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") });
    }
}

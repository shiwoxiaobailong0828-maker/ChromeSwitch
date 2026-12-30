using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using ChromeSwitch.SystemLayer.Updates;
using ChromeSwitch.Updates;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class UpdateTests
{
    private const string Asset = "https://github.com/shiwoxiaobailong0828-maker/ChromeSwitch/releases/download/v1.10.0/ChromeSwitch.exe";
    private static readonly byte[] Payload = [10, 20, 30];
    private static readonly Release NewRelease = new(new Version(1,10,0), Payload.Length, SHA256.HashData(Payload));

    private static byte[] Metadata(string tag = "v1.10.0", string url = Asset, long size = 3,
        string? digest = null, int count = 1, bool draft = false, bool prerelease = false) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            draft, prerelease, tag_name = tag,
            assets = Enumerable.Repeat(new
            {
                name = "ChromeSwitch.exe", state = "uploaded", size, browser_download_url = url,
                digest = digest ?? "sha256:" + Convert.ToHexString(NewRelease.Sha256)
            }, count)
        });

    private sealed class Responses(params HttpResponseMessage[] messages) : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(messages[Requests.Count - 1]);
        }
    }

    private static HttpResponseMessage Ok(byte[] bytes) => new(HttpStatusCode.OK) {Content=new ByteArrayContent(bytes)};
    private static HttpResponseMessage Redirect(string url) => new(HttpStatusCode.Found) {Headers={ Location=new Uri(url) }};

    [Theory]
    [InlineData("v1.4.0")]
    [InlineData("v1.4.1")]
    [InlineData("v1.3.99")]
    public async Task CurrentOrOlderReleaseNeverStartsDownload(string tag)
    {
        var handler = new Responses(Ok(Metadata(tag, count:0)));
        using var client = new GitHubReleaseClient(handler);
        Assert.Empty(handler.Requests);
        Assert.Null(await client.CheckAsync(new Version(1,4,1), default));
        Assert.Equal(GitHubReleaseClient.Latest, Assert.Single(handler.Requests));
    }

    [Fact]
    public async Task NumericVersionOrderAndVerifiedRedirectedStream()
    {
        const string cdn = "https://release-assets.githubusercontent.com/github-production-release-asset/test";
        var handler = new Responses(Ok(Metadata()), Redirect(cdn), Ok(Payload));
        using var client = new GitHubReleaseClient(handler);
        var release = await client.CheckAsync(new Version(1,9,9), default);
        Assert.NotNull(release);
        Assert.Equal(new Version(1,10,0),release.Version);
        using var output = new MemoryStream();
        await client.DownloadAsync(release,output,null,default);
        Assert.Equal(Payload,output.ToArray());
        Assert.Equal(new[] {GitHubReleaseClient.Latest, Asset, cdn},handler.Requests);
    }

    [Fact]
    public void RejectMalformedPreviewAmbiguousOrUnverifiableAssets()
    {
        foreach (var data in new[] { Metadata("v1.10.0-rc.1"), Metadata("v1.10"), Metadata("v01.10.0"),
            Metadata(draft:true), Metadata(prerelease:true), Metadata(size:0), Metadata(size:long.MaxValue),
            Metadata(url:Asset.Replace("v1.10.0","v2.0.0")), Metadata(url:Asset.Replace("github.com","github.invalid")),
            Metadata(digest:""), Metadata(digest:"sha256:"+new string('g',64)), Metadata(count:0), Metadata(count:2) })
            Assert.Throws<UpdateException>(() => GitHubReleaseClient.Parse(data,new Version(1,1,0)));
        Assert.Throws<JsonException>(() => GitHubReleaseClient.Parse(
            """{"tag_name":"v1.4.0","tag_name":"v1.5.0"}"""u8.ToArray(),new Version(1,1,0)));
    }

    [Theory]
    [InlineData("https://release-assets.githubusercontent.com.example.org/")]
    [InlineData("http://release-assets.githubusercontent.com/")]
    [InlineData("https://objects.githubusercontent.com:1234/")]
    [InlineData("https://user@objects.githubusercontent.com/")]
    [InlineData("file:///C:/example.exe")]
    public async Task RefuseUntrustedRedirectBeforeFollowingIt(string target)
    {
        var handler = new Responses(Redirect(target));
        using var client = new GitHubReleaseClient(handler);
        await Assert.ThrowsAsync<UpdateException>(() => client.DownloadAsync(NewRelease,Stream.Null,null,default));
        Assert.Equal(Asset,Assert.Single(handler.Requests));
    }

    [Fact]
    public async Task TruncationCorruptionOversizeAndRateLimitFailClosed()
    {
        foreach (var response in new[] { Ok([10,20]), Ok([10,20,31]), Ok([10,20,30,40]),
            new HttpResponseMessage(HttpStatusCode.PartialContent), new HttpResponseMessage(HttpStatusCode.TooManyRequests) })
        {
            using var client = new GitHubReleaseClient(new Responses(response));
            await Assert.ThrowsAsync<UpdateException>(() => client.DownloadAsync(NewRelease,Stream.Null,null,default));
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void RejectedBinaryAndFailedRestartPreserveOriginal(bool wrongVersion, bool wrongHash)
    {
        using var folder = new TestTempDirectory();
        var installed = folder.FilePath("ChromeSwitch.exe");
        var temp = folder.FilePath("download.tmp");
        File.WriteAllBytes(installed,Payload);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName,"ChromeSwitch.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
#if DEBUG
        const string config = "Debug";
#else
        const string config = "Release";
#endif
        var app = Path.Combine(dir.FullName,"src","ChromeSwitch","bin",config,"net10.0-windows","win-x64","ChromeSwitch.exe");
        File.Copy(app,temp);
        var bytes = File.ReadAllBytes(temp);
        Assert.Equal(PortableUpdate.Current,PortableUpdate.FileVersion(temp));
        var release = new Release(wrongVersion ? new Version(9,0,0) : PortableUpdate.Current,bytes.Length,
            wrongHash ? new byte[32] : SHA256.HashData(bytes));
        var started = false;
        Assert.Throws<UpdateException>(() => PortableUpdate.Install(installed,temp,Guid.NewGuid(),release,
            (_,_) => { started = true; throw new IOException("Simulated failed launch"); }));
        Assert.Equal(!wrongVersion && !wrongHash,started);
        Assert.Equal(Payload,File.ReadAllBytes(installed));
        Assert.Empty(Directory.GetFiles(folder.Path,"*.bak"));
    }
}

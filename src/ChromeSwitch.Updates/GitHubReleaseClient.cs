using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ChromeSwitch.Updates;

internal sealed record Release(Version Version, long Size, byte[] Sha256);
internal sealed class UpdateException(string message) : Exception(message);

// No polling or configurable feed. Only the management window creates a client,
// for the duration of one user-initiated check and its optional download.
internal sealed class GitHubReleaseClient : IDisposable
{
    private const string Repository = "shiwoxiaobailong0828-maker/ChromeSwitch";
    internal const string Latest = $"https://api.github.com/repos/{Repository}/releases/latest";
    private const int MaxDownload = 320 * 1024 * 1024;
    private readonly HttpClient _client;

    internal GitHubReleaseClient() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { }

    internal GitHubReleaseClient(HttpMessageHandler handler)
    {
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("ChromeSwitch-Updater");
    }

    public void Dispose() => _client.Dispose();

    private static string AssetUrl(Version version) =>
        $"https://github.com/{Repository}/releases/download/v{version}/ChromeSwitch.exe";

    internal async Task<Release?> CheckAsync(Version current, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        using var response = await GetAsync(new Uri(Latest), deadline.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new UpdateException("找不到正式发布记录，请稍后再试。");
        RequireSuccess(response);
        await response.Content.LoadIntoBufferAsync(1024 * 1024, deadline.Token).ConfigureAwait(false);
        var metadata = await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
        return Parse(metadata, current);
    }

    internal static Release? Parse(byte[] metadata, Version current)
    {
        using var doc = JsonDocument.Parse(metadata, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString();
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            tag is not ['v', ..] || !Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || version.Revision != -1 || tag != $"v{version}")
            throw new UpdateException("无法确认正式版本号，已停止更新。");
        if (version <= current) return null;

        var assets = root.GetProperty("assets").EnumerateArray()
            .Where(asset => asset.GetProperty("name").GetString() == "ChromeSwitch.exe").ToArray();
        if (assets.Length != 1 || assets[0].GetProperty("state").GetString() != "uploaded" ||
            assets[0].GetProperty("browser_download_url").GetString() != AssetUrl(version))
            throw new UpdateException("未找到可信的 ChromeSwitch.exe，已停止更新。");
        var asset = assets[0];
        var size = asset.GetProperty("size").GetInt64();
        if (size is <= 0 or > MaxDownload || !asset.TryGetProperty("digest", out var digest) ||
            digest.GetString() is not { Length: 71 } hash || !hash.StartsWith("sha256:", StringComparison.Ordinal) ||
            !hash[7..].All(char.IsAsciiHexDigit))
            throw new UpdateException("发布文件缺少有效的大小或 SHA-256 校验值。");
        return new Release(version, size, Convert.FromHexString(hash.AsSpan(7)));
    }

    internal async Task DownloadAsync(Release release, Stream output, IProgress<int>? progress, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        token = deadline.Token;
        using var first = await GetAsync(new Uri(AssetUrl(release.Version)), token).ConfigureAwait(false);
        using var redirected = IsRedirect(first.StatusCode)
            ? await GetAsync(ValidateRedirect(first.Headers.Location), token).ConfigureAwait(false) : null;
        var response = redirected ?? first;
        RequireSuccess(response);
        if (response.Content.Headers.ContentLength is long length && length != release.Size)
            throw new UpdateException("下载文件大小与发布记录不一致。");

        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long received = 0;
        int previous = -1;
        int count;
        while ((count = await source.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            received += count;
            if (received > release.Size) throw new UpdateException("下载文件超过预期大小。");
            hash.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            int percent = (int)(100 * received / release.Size);
            if (percent != previous) progress?.Report(percent);
            previous = percent;
        }
        if (received != release.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), release.Sha256))
            throw new UpdateException("下载不完整或 SHA-256 校验失败，已保留当前版本。");
    }

    private async Task<HttpResponseMessage> GetAsync(Uri url, CancellationToken token)
    {
        try
        {
            return await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw new UpdateException("连接 GitHub 失败，请检查网络后重试。");
        }
    }

    private static void RequireSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new UpdateException("GitHub 暂时限制了访问，请稍后重试。");
        if (response.StatusCode != HttpStatusCode.OK)
            throw new UpdateException($"GitHub 返回 HTTP {(int)response.StatusCode}，已停止更新。");
    }

    private static bool IsRedirect(HttpStatusCode code) => (int)code is 301 or 302 or 303 or 307 or 308;

    private static Uri ValidateRedirect(Uri? location)
    {
        if (location is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0,
                Host: "release-assets.githubusercontent.com" or "objects.githubusercontent.com" })
            throw new UpdateException("下载地址不属于 GitHub 发布服务，已停止更新。");
        return location;
    }
}

// Compiled only into the disposable old version built by UpdateSmoke.ps1.
// Supply HTTP responses from the test directory. Never contacts a real service.
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

internal sealed class UpdateFixture : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        string root = Path.GetDirectoryName(Environment.ProcessPath!)!;
        var url = request.RequestUri!.AbsoluteUri;
        await File.AppendAllTextAsync(Path.Combine(root, "requests.txt"), url + "\n", token);
        var mode = File.ReadAllText(Path.Combine(root, "mode.txt")).Trim();
        var exe = Path.Combine(root, "package.bin");
        var version = mode == "current" ? "1.4.0" : File.ReadAllText(Path.Combine(root, "version.txt")).Trim();
        var asset = $"https://github.com/shiwoxiaobailong0828-maker/ChromeSwitch/releases/download/v{version}/ChromeSwitch.exe";
        if (url == "https://api.github.com/repos/shiwoxiaobailong0828-maker/ChromeSwitch/releases/latest")
        {
            var sha = mode == "corrupt" ? new string('0', 64) : File.ReadAllText(Path.Combine(root,"sha.txt")).Trim();
            var metadata = new { tag_name = "v" + version, draft = false, prerelease = false,
                assets = new[] { new { name = "ChromeSwitch.exe", state = "uploaded", size = new FileInfo(exe).Length,
                    browser_download_url = asset, digest = "sha256:" + sha } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(metadata)) };
        }
        if (url != asset) throw new InvalidOperationException(url);
        if (mode == "cancel") await Task.Delay(TimeSpan.FromSeconds(15), token);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(exe)) };
    }
}

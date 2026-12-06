using System.IO;
using System.Runtime.InteropServices;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Browsers;
using ChromeSwitch.SystemLayer.Files;
using ChromeSwitch.SystemLayer.Paths;
using ChromeSwitch.SystemLayer.Processes;
using Microsoft.Win32;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class DiscoveryCompletionTests
{
    private const string Clients = @"Software\Clients\StartMenuInternet";
    private const string Self = @"C:\App\ChromeSwitch.exe";

    [Fact]
    public async Task LocalizedString空值和异常均回退登记ID()
    {
        var registry = new FakeRegistryBackend();
        var files = new FakeLocalFileSystem();
        foreach (var id in new[] { "NullName", "EmptyName", "BrokenName" })
        {
            var path = $@"C:\{id}\browser.exe";
            files.AddFile(path);
            Seed(registry, id, path, $"@{id}");
        }

        var resolver = new FallbackResolver();
        var discovery = new RegistryBrowserDiscovery(registry, files, Self, resolver);

        var result = await discovery.DiscoverAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        Assert.Equal(3, result.Items.Count);
        Assert.All(result.Items, item => Assert.Equal(item.RegistrationId, item.DisplayName));
        Assert.Contains(result.Warnings, warning => warning.Code == "BROWSER_NAME_FALLBACK");
        Assert.DoesNotContain(registry.Operations, operation =>
            operation.Action is "Set" or "Create" or "DeleteKey" or "DeleteValue");
    }

    [Fact]
    public async Task 非ChromeSwitch登记ID但exe等于当前程序仍被排除()
    {
        var registry = new FakeRegistryBackend();
        var files = new FakeLocalFileSystem();
        files.AddFile(Self);
        Seed(registry, "AliasEntry", Self);
        var discovery = new RegistryBrowserDiscovery(
            registry,
            files,
            Self,
            new FallbackResolver());

        var result = await discovery.DiscoverAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task 指向当前程序的重解析别名在发现和启动两处都被拒绝()
    {
        const string alias = @"C:\Alias\browser.exe";
        var registry = new FakeRegistryBackend();
        var files = new FakeLocalFileSystem();
        files.AddFile(Self);
        files.AddFile(alias);
        files.Attributes[alias] = FileAttributes.ReparsePoint;
        files.Links[alias] = Self;
        Seed(registry, "AliasEntry", alias);
        var discovery = new RegistryBrowserDiscovery(
            registry,
            files,
            Self,
            new FallbackResolver());

        var found = await discovery.DiscoverAsync(CancellationToken.None);
        var launcher = new BrowserLauncher(
            new FakeProcessStarter(),
            files,
            new PortablePathProvider(Self),
            new UrlValidator(new HostNameNormalizer()));
        var url = new UrlValidator(new HostNameNormalizer()).Validate("https://example.com/");
        var process = new FakeProcessStarter();
        launcher = new BrowserLauncher(
            process,
            files,
            new PortablePathProvider(Self),
            new UrlValidator(new HostNameNormalizer()));
        var launched = launcher.Launch(new LaunchRequest(
            new ResolvedLaunchTarget(new OpenTarget(OpenTargetKind.OtherBrowser, "AliasEntry"), alias),
            url.Value!,
            LaunchMode.Normal));

        Assert.Empty(found.Items);
        Assert.False(launched.IsSuccess);
        Assert.Equal("LAUNCH_TARGET_INVALID", launched.Error!.Code);
        Assert.Empty(process.Requests);
    }

    [Fact]
    public void exe重解析到网络位置时拒绝且不探测最终网络文件()
    {
        const string alias = @"C:\Alias\browser.exe";
        const string network = @"\\server\share\browser.exe";
        var files = new FakeLocalFileSystem();
        files.AddFile(alias);
        files.Attributes[alias] = FileAttributes.ReparsePoint;
        files.Links[alias] = network;
        var validator = new LocalPathValidator(files);

        var valid = validator.TryGetLocalExecutable(alias, out _);

        Assert.False(valid);
        Assert.DoesNotContain(network, files.FileCheckPaths);
    }

    [Fact]
    public void Chrome定位所需文件名在重解析后再次复核()
    {
        const string alias = @"C:\Alias\chrome.exe";
        const string actual = @"C:\Other\other.exe";
        var files = new FakeLocalFileSystem();
        files.AddFile(alias);
        files.AddFile(actual);
        files.Attributes[alias] = FileAttributes.ReparsePoint;
        files.Links[alias] = actual;
        var validator = new LocalPathValidator(files);

        var valid = validator.TryGetLocalExecutable(alias, out _, "chrome.exe");

        Assert.False(valid);
    }

    private static void Seed(FakeRegistryBackend registry, string id, string executable, string? localized = null)
    {
        var path = Clients + "\\" + id;
        if (localized is not null)
        {
            registry.SeedValue(
                RegistryHive.CurrentUser,
                RegistryView.Registry64,
                path,
                "LocalizedString",
                localized);
        }

        registry.SeedValue(
            RegistryHive.CurrentUser,
            RegistryView.Registry64,
            path + @"\shell\open\command",
            null,
            $"\"{executable}\"");
    }

    private sealed class FallbackResolver : ILocalizedStringResolver
    {
        public string? Resolve(string indirectText)
        {
            if (indirectText.Contains("Broken", StringComparison.Ordinal))
            {
                throw new ExternalException("合成本地资源损坏");
            }

            return indirectText.Contains("Null", StringComparison.Ordinal) ? null : string.Empty;
        }
    }
}

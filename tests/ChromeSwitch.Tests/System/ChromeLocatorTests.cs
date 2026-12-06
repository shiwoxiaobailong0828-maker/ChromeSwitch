using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Chrome;
using Microsoft.Win32;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class ChromeLocatorTests
{
    [Fact]
    public async Task 七级来源全部有效时严格选择当前用户64位登记()
    {
        var context = CreateContext();
        SeedAllSources(context);

        var result = await context.Locator.LocateAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(context.RegistryPaths[0], result.Value!.ExecutablePath);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task 每级定位来源均可独立生效(int successfulIndex)
    {
        var context = CreateContext();
        SeedAllSources(context);
        for (var index = 0; index < successfulIndex; index++)
        {
            context.Files.Files.Remove(GetSourcePath(context, index));
        }

        var result = await context.Locator.LocateAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(GetSourcePath(context, successfulIndex), result.Value!.ExecutablePath);
    }

    [Fact]
    public async Task 非chrome文件名和网络路径均被拒绝()
    {
        var context = CreateContext();
        context.Registry.SeedValue(
            RegistryHive.CurrentUser,
            RegistryView.Registry64,
            AppPaths,
            null,
            @"\\server\share\chrome.exe");
        context.Registry.SeedValue(
            RegistryHive.CurrentUser,
            RegistryView.Registry32,
            AppPaths,
            null,
            @"C:\Browser\edge.exe");
        context.Files.AddFile(@"C:\Browser\edge.exe");

        var result = await context.Locator.LocateAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("CHROME_NOT_FOUND", result.Error!.Code);
    }

    [Fact]
    public async Task 登记读取失败不伪装成普通未安装()
    {
        var context = CreateContext();
        context.Registry.FailOperation = operation => operation.Action == "Open";

        var result = await context.Locator.LocateAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("CHROME_DISCOVERY_FAILED", result.Error!.Code);
    }

    private static void SeedAllSources(Context context)
    {
        for (var index = 0; index < 4; index++)
        {
            context.Registry.SeedValue(
                Views[index].Hive,
                Views[index].View,
                AppPaths,
                null,
                $"\"{context.RegistryPaths[index]}\" --args");
            context.Files.AddFile(context.RegistryPaths[index]);
        }

        for (var index = 0; index < 3; index++)
        {
            context.Files.AddFile(context.EnvironmentPaths[index]);
        }
    }

    private static string GetSourcePath(Context context, int index)
    {
        return index < 4
            ? context.RegistryPaths[index]
            : context.EnvironmentPaths[index - 4];
    }

    private static Context CreateContext()
    {
        var registry = new FakeRegistryBackend();
        var files = new FakeLocalFileSystem();
        var environment = new Dictionary<string, string?>
        {
            ["ProgramFiles"] = @"C:\Env64",
            ["ProgramFiles(x86)"] = @"C:\Env32",
            ["LOCALAPPDATA"] = @"C:\EnvLocal",
        };
        var environmentPaths = new[]
        {
            @"C:\Env64\Google\Chrome\Application\chrome.exe",
            @"C:\Env32\Google\Chrome\Application\chrome.exe",
            @"C:\EnvLocal\Google\Chrome\Application\chrome.exe",
        };
        var registryPaths = Enumerable.Range(0, 4)
            .Select(index => $@"C:\Registry{index}\chrome.exe")
            .ToArray();
        return new Context(
            new ChromeLocator(registry, files, environment),
            registry,
            files,
            registryPaths,
            environmentPaths);
    }

    private const string AppPaths = @"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe";

    private static readonly (RegistryHive Hive, RegistryView View)[] Views =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64),
        (RegistryHive.CurrentUser, RegistryView.Registry32),
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
    ];

    private sealed record Context(
        ChromeLocator Locator,
        FakeRegistryBackend Registry,
        FakeLocalFileSystem Files,
        string[] RegistryPaths,
        string[] EnvironmentPaths);
}

using ChromeSwitch.SystemLayer.Browsers;
using Microsoft.Win32;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class RegistryBrowserDiscoveryTests
{
    private const string Clients = @"Software\Clients\StartMenuInternet";

    [Fact]
    public async Task 四视图重复ID按固定顺序先到先得()
    {
        var context = CreateContext();
        foreach (var view in Views)
        {
            var path = $@"C:\{view.View}{view.Hive}\firefox.exe";
            context.Files.AddFile(path);
            Seed(context.Registry, view, "Firefox", "Firefox", $"\"{path}\"");
        }

        var result = await context.Discovery.DiscoverAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        var browser = Assert.Single(result.Items);
        Assert.Equal($@"C:\Registry64{RegistryHive.CurrentUser}\firefox.exe", browser.ExecutablePath);
        Assert.Equal(3, result.Warnings.Count(warning => warning.Code == "BROWSER_DUPLICATE"));
    }

    [Fact]
    public async Task 四个视图均可提供独立浏览器且单项损坏不阻塞其他项()
    {
        var context = CreateContext();
        var names = new[] { "Firefox", "MSEdge", "Brave", "Vivaldi" };
        for (var index = 0; index < Views.Length; index++)
        {
            var path = $@"C:\Browser{index}\browser.exe";
            context.Files.AddFile(path);
            Seed(context.Registry, Views[index], names[index], names[index], path);
        }

        var path1 = Views[0];
        Seed(context.Registry, path1, "Broken", "Broken", @"relative\bad.exe");

        var result = await context.Discovery.DiscoverAsync(CancellationToken.None);

        Assert.Equal(4, result.Items.Count);
        Assert.Equal(
            names.OrderBy(x => x).ToArray(),
            result.Items.Select(item => item.RegistrationId).OrderBy(x => x).ToArray());
        Assert.Contains(result.Warnings, warning => warning.Code == "BROWSER_INVALID");
    }

    [Fact]
    public async Task 显示名优先默认值并对LocalizedString本地解析降级()
    {
        var context = CreateContext();
        var localizedPath = @"C:\Localized\browser.exe";
        var defaultPath = @"C:\Default\browser.exe";
        context.Files.AddFile(localizedPath);
        context.Files.AddFile(defaultPath);
        Seed(context.Registry, Views[0], "Localized", null, localizedPath, "@合成资源");
        Seed(context.Registry, Views[0], "DefaultName", "默认名称", defaultPath, "@不应读取");
        context.Resolver.Value = "本地显示名";

        var result = await context.Discovery.DiscoverAsync(CancellationToken.None);

        Assert.Equal("本地显示名", result.Items.Single(item => item.RegistrationId == "Localized").DisplayName);
        Assert.Equal("默认名称", result.Items.Single(item => item.RegistrationId == "DefaultName").DisplayName);
        Assert.Equal(["@合成资源"], context.Resolver.Inputs);
    }

    [Fact]
    public async Task 排除自身和明确Chrome但不按包含Chrome文本泛化排除()
    {
        var context = CreateContext();
        var self = @"C:\App\ChromeSwitch.exe";
        var chrome = @"C:\Google\chrome.exe";
        var named = @"C:\Named\browser.exe";
        var keep = @"C:\Notes\notes.exe";
        context.Files.AddFile(self);
        context.Files.AddFile(chrome);
        context.Files.AddFile(named);
        context.Files.AddFile(keep);
        context = context with
        {
            Discovery = new RegistryBrowserDiscovery(
                context.Registry,
                context.Files,
                self,
                context.Resolver),
        };
        Seed(context.Registry, Views[0], "ChromeSwitch", "伪装自身", self);
        Seed(context.Registry, Views[0], "Chrome", "Google Chrome", chrome);
        Seed(context.Registry, Views[0], "NamedGoogle", "Google Chrome", named);
        Seed(context.Registry, Views[0], "ChromeNotes", "Chrome 笔记浏览器", keep);

        var result = await context.Discovery.DiscoverAsync(CancellationToken.None);

        var browser = Assert.Single(result.Items);
        Assert.Equal("ChromeNotes", browser.RegistrationId);
        Assert.Equal(keep, browser.ExecutablePath);
    }

    [Fact]
    public async Task 登记命令参数不会进入发现结果且全部视图失败为致命错误()
    {
        var context = CreateContext();
        var path = @"C:\Firefox\firefox.exe";
        context.Files.AddFile(path);
        Seed(context.Registry, Views[0], "Firefox", "Firefox", $"\"{path}\" --profile bad %1");

        var valid = await context.Discovery.DiscoverAsync(CancellationToken.None);
        context.Registry.FailOperation = operation => operation.Action == "Open";
        var failed = await context.Discovery.DiscoverAsync(CancellationToken.None);

        Assert.Equal(path, valid.Items.Single().ExecutablePath);
        Assert.Equal("BROWSER_DISCOVERY_FAILED", failed.FatalError!.Code);
    }

    private static Context CreateContext()
    {
        var registry = new FakeRegistryBackend();
        var files = new FakeLocalFileSystem();
        var resolver = new FakeLocalizedStringResolver();
        return new Context(
            new RegistryBrowserDiscovery(
                registry,
                files,
                @"C:\App\ChromeSwitch.exe",
                resolver),
            registry,
            files,
            resolver);
    }

    private static void Seed(
        FakeRegistryBackend registry,
        (RegistryHive Hive, RegistryView View) view,
        string id,
        string? displayName,
        string command,
        string? localized = null)
    {
        var path = Clients + "\\" + id;
        if (displayName is not null)
        {
            registry.SeedValue(view.Hive, view.View, path, null, displayName);
        }

        if (localized is not null)
        {
            registry.SeedValue(view.Hive, view.View, path, "LocalizedString", localized);
        }

        registry.SeedValue(
            view.Hive,
            view.View,
            path + @"\shell\open\command",
            null,
            command);
    }

    private static readonly (RegistryHive Hive, RegistryView View)[] Views =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64),
        (RegistryHive.CurrentUser, RegistryView.Registry32),
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
    ];

    private sealed record Context(
        RegistryBrowserDiscovery Discovery,
        FakeRegistryBackend Registry,
        FakeLocalFileSystem Files,
        FakeLocalizedStringResolver Resolver);

    private sealed class FakeLocalizedStringResolver : ILocalizedStringResolver
    {
        public string? Value { get; set; }

        public List<string> Inputs { get; } = [];

        public string? Resolve(string indirectText)
        {
            Inputs.Add(indirectText);
            return Value;
        }
    }
}

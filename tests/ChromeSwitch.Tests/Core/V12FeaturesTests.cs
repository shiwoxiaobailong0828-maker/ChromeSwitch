using System.IO;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Paths;
using ChromeSwitch.SystemLayer.Processes;
using ChromeSwitch.SystemLayer.Registration;
using ChromeSwitch.Tests.SystemLayerTests;
using ChromeSwitch.UI.Input;
using System.Windows.Input;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class V12FeaturesTests
{
    [Fact]
    public void 通配符域名和路径前缀规范化正确且拒绝非法格式()
    {
        var normalizer = new HostNameNormalizer();

        var wildcard = normalizer.NormalizeRulePattern("*.Company.COM");
        Assert.True(wildcard.IsSuccess);
        Assert.Equal("*.company.com", wildcard.Value.Host);
        Assert.Null(wildcard.Value.PathPrefix);

        var path = normalizer.NormalizeRulePattern("GitHub.com/MyOrg/*");
        Assert.True(path.IsSuccess);
        Assert.Equal("github.com", path.Value.Host);
        Assert.Equal("/MyOrg", path.Value.PathPrefix);

        var combined = normalizer.NormalizeRulePattern("*.corp.example/admin/");
        Assert.True(combined.IsSuccess);
        Assert.Equal("*.corp.example", combined.Value.Host);
        Assert.Equal("/admin", combined.Value.PathPrefix);

        Assert.False(normalizer.NormalizeRulePattern("https://github.com/org").IsSuccess);
        Assert.False(normalizer.NormalizeRulePattern("sub.*.example.com").IsSuccess);
        Assert.False(normalizer.NormalizeRulePattern("github.com/a/../b").IsSuccess);
        Assert.False(normalizer.NormalizeRulePattern("github.com/a?x=1").IsSuccess);
    }

    [Fact]
    public void 规则匹配按路径最长到精确域名到泛域名优先级工作()
    {
        var matcher = new RuleMatcher();
        var validator = new UrlValidator(new HostNameNormalizer());
        var rules = new[]
        {
            new DomainRule("*.company.com", new OpenTarget(OpenTargetKind.ChromeProfile, "Default")),
            new DomainRule("*.corp.company.com", new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1")),
            new DomainRule("github.com", new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 2")),
            new DomainRule("github.com", new OpenTarget(OpenTargetKind.ChromeProfile, "Default"), "/my-org"),
            new DomainRule("github.com", new OpenTarget(OpenTargetKind.OtherBrowser, "MSEdge"), "/my-org/docs"),
        };

        var url1 = validator.Validate("https://github.com/my-org/docs/start").Value!;
        Assert.Equal("MSEdge", matcher.Match(url1, rules).Value!.Target.Id);

        var url2 = validator.Validate("https://github.com/my-org/repo").Value!;
        Assert.Equal("Default", matcher.Match(url2, rules).Value!.Target.Id);

        var url3 = validator.Validate("https://github.com/my-org2/repo").Value!;
        Assert.Equal("Profile 2", matcher.Match(url3, rules).Value!.Target.Id);

        var url4 = validator.Validate("https://a.corp.company.com/home").Value!;
        Assert.Equal("Profile 1", matcher.Match(url4, rules).Value!.Target.Id);

        var url5 = validator.Validate("https://wiki.company.com/").Value!;
        Assert.Equal("Default", matcher.Match(url5, rules).Value!.Target.Id);

        var url6 = validator.Validate("https://company.com/").Value!;
        Assert.Null(matcher.Match(url6, rules).Value);
    }

    [Fact]
    public void UrlSanitizer净化营销追踪参数并从文本提取首个网址()
    {
        var validator = new UrlValidator(new HostNameNormalizer());
        var dirty = validator.Validate("https://example.com/post?id=42&utm_source=chat&fbclid=abc&spm=1.2#sec").Value!;
        Assert.True(UrlSanitizer.HasTrackingParameters(dirty));
        var cleaned = UrlSanitizer.ApplyIfNeeded(dirty, stripTrackingParameters: true);
        Assert.Equal("https://example.com/post?id=42#sec", cleaned.OriginalText);

        var extracted = UrlSanitizer.ExtractFirstHttpUrl("看看这个链接：https://github.com/foo/bar?x=1，挺好用的！");
        Assert.Equal("https://github.com/foo/bar?x=1", extracted);
        Assert.Null(UrlSanitizer.ExtractFirstHttpUrl("这里没有网址只有 file:///C:/a.txt"));
    }

    [Fact]
    public void CommandLineParser支持剪贴板CLI和扩展协议()
    {
        var parser = new CommandLineParser();

        var clip = parser.Parse("ChromeSwitch.exe --clipboard", ["--clipboard"]);
        Assert.Equal(StartupInputKind.Clipboard, clip.Kind);

        var list = parser.Parse("ChromeSwitch.exe --list-targets --json", ["--list-targets", "--json"]);
        Assert.Equal(StartupInputKind.ListTargets, list.Kind);
        Assert.True(list.JsonOutput);

        var open = parser.Parse(
            "ChromeSwitch.exe --open --target \"Profile 1\" --incognito https://example.com/",
            ["--open", "--target", "Profile 1", "--incognito", "https://example.com/"]);
        Assert.Equal(StartupInputKind.DirectOpen, open.Kind);
        Assert.Equal("Profile 1", open.DirectOpen!.TargetId);
        Assert.True(open.DirectOpen.Incognito);

        var proto = parser.Parse(
            "ChromeSwitch.exe --single-argument chromeswitch://pick?url=https%3A%2F%2Fexample.com%2Fa",
            ["--single-argument", "chromeswitch://pick?url=https%3A%2F%2Fexample.com%2Fa"]);
        Assert.Equal(StartupInputKind.Url, proto.Kind);
        Assert.Equal(StartupSource.CompanionProtocol, proto.Source);
        Assert.Equal("https://example.com/a", proto.RawUrl);
    }

    [Fact]
    public async Task 配置持久化主题追踪净化与来源应用规则()
    {
        using var dir = new TestTempDirectory();
        var repo = new JsonConfigRepository(dir.FilePath("config.json"), new HostNameNormalizer());

        Assert.True((await repo.SaveThemeAsync("light", CancellationToken.None)).IsSuccess);
        Assert.True((await repo.SaveStripTrackingAsync(true, CancellationToken.None)).IsSuccess);
        Assert.True((await repo.SaveAutoSaveAsync(true, CancellationToken.None)).IsSuccess);
        Assert.True((await repo.SaveSourceAppRulesAsync(
            [new SourceAppRule("Feishu", new OpenTarget(OpenTargetKind.ChromeProfile, "Default"), SourceAppAction.Highlight)],
            CancellationToken.None)).IsSuccess);

        var loaded = await repo.LoadAsync(CancellationToken.None);
        Assert.True(loaded.IsSuccess);
        Assert.Equal("light", loaded.Config.Theme);
        Assert.True(loaded.Config.StripTrackingParameters);
        Assert.True(loaded.Config.AutoSavePreferences);
        Assert.Single(loaded.Config.SourceAppRules);
        Assert.Equal("Feishu", loaded.Config.SourceAppRules[0].ProcessName);
    }

    [Fact]
    public async Task 规则仓储支持通配符路径及导入导出备份()
    {
        using var dir = new TestTempDirectory();
        var rulesPath = dir.FilePath("rules.json");
        var backupPath = dir.FilePath("backup.json");
        var repo = new JsonRuleRepository(rulesPath, new HostNameNormalizer());

        var up1 = await repo.UpsertPatternAsync("*.company.com", new OpenTarget(OpenTargetKind.ChromeProfile, "Default"), CancellationToken.None);
        var up2 = await repo.UpsertPatternAsync("github.com/org/*", new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1"), CancellationToken.None);
        Assert.True(up1.IsSuccess, up1.Error?.UserMessage);
        Assert.True(up2.IsSuccess, up2.Error?.UserMessage);

        var exported = await repo.ExportRulesAsync(backupPath, CancellationToken.None);
        Assert.True(exported.IsSuccess);
        Assert.Equal(2, exported.Value);

        var targetRepo = new JsonRuleRepository(dir.FilePath("rules2.json"), new HostNameNormalizer());
        var imported = await targetRepo.ImportRulesAsync(backupPath, CancellationToken.None);
        Assert.True(imported.IsSuccess, imported.Error?.UserMessage);
        Assert.Equal(2, imported.Value!.Added);

        var reloaded = await targetRepo.LoadAsync(CancellationToken.None);
        Assert.Equal(2, reloaded.Rules.Count);
        Assert.Contains(reloaded.Rules, r => r.Pattern == "*.company.com");
        Assert.Contains(reloaded.Rules, r => r.Pattern == "github.com/org");
    }

    [Fact]
    public async Task 扩展协议强制弹窗且来源应用高亮预选生效()
    {
        var normalizer = new HostNameNormalizer();
        var validator = new UrlValidator(normalizer);
        var configRepo = new FakeConfigRepository();
        var ruleRepo = new FakeRuleRepository();
        var target = new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1");
        configRepo.LoadResult = ConfigReadResult.Success(new AppConfig(
            ChromeDisplayPreferences.Empty,
            OtherBrowserDisplayPreferences.Empty,
            theme: "light",
            stripTrackingParameters: true,
            autoSavePreferences: false,
            sourceAppRules: [new SourceAppRule("Feishu", target, SourceAppAction.Highlight)]));
        ruleRepo.LoadResult = RuleReadResult.Success([new DomainRule("example.com", target)]);

        var catalog = new CatalogSnapshot(
            [new ChromeProfile("Default", "Default", null, null), new ChromeProfile("Profile 1", "Work", null, null)],
            [],
            [new ChromeProfile("Default", "Default", null, null), new ChromeProfile("Profile 1", "Work", null, null)],
            [],
            [new OpenTarget(OpenTargetKind.ChromeProfile, "Default"), target]);
        var coordinator = new StartupCoordinator(
            validator,
            configRepo,
            ruleRepo,
            new RuleMatcher(),
            new FakeTargetResolver(),
            new FakeCatalogService { Result = new CatalogServiceResult(catalog, []) },
            new FakeParentProcess("Feishu"));

        var protoPlan = await coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/?utm_source=x", StartupSource.CompanionProtocol),
            shiftPressed: false,
            CancellationToken.None);
        Assert.Equal(StartupPlanKind.ShowPicker, protoPlan.Kind);
        Assert.True(protoPlan.Session!.ForcedByProtocol);
        Assert.Equal("light", protoPlan.ThemePreference);

        var highlightPlan = await coordinator.CreatePlanAsync(
            StartupInput.Url("https://other.example/", StartupSource.RegisteredUrl),
            shiftPressed: false,
            CancellationToken.None);
        Assert.Equal(StartupPlanKind.ShowPicker, highlightPlan.Kind);
        Assert.Equal("Feishu", highlightPlan.Session!.SourceAppName);
        Assert.Equal(target, highlightPlan.Session.HighlightedTarget);
    }

    [Fact]
    public void 扩展协议注册和清理幂等且BrowserLauncher支持多浏览器隐私模式()
    {
        var context = RegistrationTestContext.Create();
        Assert.False(context.Service.IsProtocolRegistered(RegistrationTestContext.Exe));
        Assert.True(context.Service.RegisterProtocol(RegistrationTestContext.Exe).IsSuccess);
        Assert.True(context.Service.IsProtocolRegistered(RegistrationTestContext.Exe));
        Assert.True(context.Service.CleanupProtocol().IsSuccess);
        Assert.False(context.Service.IsProtocolRegistered(RegistrationTestContext.Exe));

        Assert.True(BrowserIncognitoSupport.TryGetPrivateSwitch(@"C:\Edge\msedge.exe", out var edgeFlag));
        Assert.Equal("--inprivate", edgeFlag);
        Assert.True(BrowserIncognitoSupport.TryGetPrivateSwitch(@"C:\Firefox\firefox.exe", out var ffFlag));
        Assert.Equal("-private-window", ffFlag);
        Assert.True(BrowserIncognitoSupport.TryGetPrivateSwitch(@"C:\Brave\brave.exe", out var braveFlag));
        Assert.Equal("--incognito", braveFlag);
        Assert.False(BrowserIncognitoSupport.TryGetPrivateSwitch(@"C:\Unknown\custom.exe", out _));

        Assert.Equal(PickerInputKind.ToggleRemember, PickerInputController.Resolve(Key.R, false, false).Kind);
        Assert.Equal(PickerInputKind.OpenIncognito, PickerInputController.Resolve(Key.I, false, false).Kind);
        Assert.Equal(PickerInputKind.CopyUrl, PickerInputController.Resolve(Key.C, false, false).Kind);
        Assert.Equal(PickerInputKind.ToggleOther, PickerInputController.Resolve(Key.Space, false, false).Kind);
        Assert.Equal(PickerInputKind.OpenSearch, PickerInputController.Resolve(Key.F, true, false).Kind);
    }

    private sealed class FakeParentProcess(string? name) : IParentProcessInspector
    {
        public string? TryGetParentProcessName() => name;
    }
}

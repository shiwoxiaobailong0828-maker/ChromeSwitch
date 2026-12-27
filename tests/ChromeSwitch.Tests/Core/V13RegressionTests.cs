using System.IO;
using System.Text.Json;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class V13RegressionTests
{
    private static readonly OpenTarget Default = new(OpenTargetKind.ChromeProfile, "Default");

    [Theory]
    [InlineData("https://example.org/#/view?utm_medium=x&tab=2", "https://example.org/#/view?utm_medium=x&tab=2")]
    [InlineData("https://example.org/?utm_id=1#/view?utm_id=2", "https://example.org/#/view?utm_id=2")]
    [InlineData("https://example.org/?x=%23&fbclid=1#?gclid=2", "https://example.org/?x=%23#?gclid=2")]
    public void 净化仅处理锚点前的查询参数(string original, string expected)
    {
        var url = new UrlValidator(new HostNameNormalizer()).Validate(original).Value!;
        Assert.Equal(original != expected, UrlSanitizer.HasTrackingParameters(url));
        Assert.Equal(expected, UrlSanitizer.ApplyIfNeeded(url, true).OriginalText);
        Assert.Same(url, UrlSanitizer.ApplyIfNeeded(url, false));
    }

    [Theory]
    [InlineData("地址：https://[::1]", "https://[::1]")]
    [InlineData("看这里（https://example.org/wiki/Foo_(bar)）。", "https://example.org/wiki/Foo_(bar)")]
    [InlineData("[https://example.org/?key[]=1&item[0]].", "https://example.org/?key[]=1&item[0]")]
    [InlineData("打开“https://example.org/a”试试", "https://example.org/a")]
    public void 剪贴板保留配对括号并排除外层标点(string text, string expected)
    {
        Assert.Equal(expected, UrlSanitizer.ExtractFirstHttpUrl(text));
    }

    [Theory]
    [InlineData("example.org")]
    [InlineData("other.example.org")]
    public async Task 剪贴板遇到域名或来源静默规则仍然弹窗(string host)
    {
        var config = new AppConfig(ChromeDisplayPreferences.Empty, OtherBrowserDisplayPreferences.Empty,
            "dark", true, false, [new SourceAppRule("Teams.Work", Default, SourceAppAction.Silent)]);
        var resolver = new FakeTargetResolver();
        var service = new StartupCoordinator(
            new UrlValidator(new HostNameNormalizer()),
            new FakeConfigRepository { LoadResult = ConfigReadResult.Success(config) },
            new FakeRuleRepository { LoadResult = RuleReadResult.Success([new DomainRule("example.org", Default)]) },
            new RuleMatcher(), resolver, new FakeCatalogService(), new Parent());

        var input = StartupInput.Url($"https://{host}/", StartupSource.Clipboard);
        var plan = await service.CreatePlanAsync(input, false, CancellationToken.None);

        Assert.Equal(StartupPlanKind.ShowPicker, plan.Kind);
        Assert.Empty(resolver.Targets);
        Assert.True(plan.Session!.StripTrackingParameters);
        Assert.False(plan.Session.ForcedByProtocol);
        Assert.Equal("dark", plan.ThemePreference);
        var normal = await service.CreatePlanAsync(
            StartupInput.Url(input.RawUrl!, StartupSource.RegisteredUrl), false, CancellationToken.None);
        Assert.Equal(StartupPlanKind.SilentLaunch, normal.Kind);
    }

    private sealed class Parent : IParentProcessInspector
    {
        public string TryGetParentProcessName() => "Teams.Work";
    }

    [Theory]
    [InlineData("/项目/文档", true)]
    [InlineData("/%E9%A1%B9%E7%9B%AE/文档", true)]
    [InlineData("/项目%2F文档", false)]
    [InlineData("/项目组/文档", false)]
    public void 中文路径与编码路径一致且保留段边界(string path, bool matched)
    {
        var url = new UrlValidator(new HostNameNormalizer()).Validate("https://example.org" + path).Value!;
        var result = new RuleMatcher().Match(url, [
            new DomainRule("example.org", Default, "/项目"),
            new DomainRule("example.org", new OpenTarget(OpenTargetKind.OtherBrowser, "Edge"))]);
        Assert.Equal(matched ? "Default" : "Edge", result.Value!.Target.Id);
    }

    [Fact]
    public async Task 带点号的来源进程名反复保存不会缩短或合并()
    {
        using var dir = new TestTempDirectory();
        var repo = new JsonConfigRepository(dir.FilePath("config.json"), new HostNameNormalizer());
        var first = await repo.SaveSourceAppRulesAsync([
            new SourceAppRule("Teams.Work.EXE", Default, SourceAppAction.Silent),
            new SourceAppRule("Teams.Home", Default)], CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error?.UserMessage);
        var next = await repo.SaveSourceAppRulesAsync(first.Value!.SourceAppRules, CancellationToken.None);
        Assert.True(next.IsSuccess, next.Error?.UserMessage);
        var saved = (await repo.LoadAsync(CancellationToken.None)).Config.SourceAppRules;
        Assert.Equal(["Teams.Work", "Teams.Home"], saved.Select(r => r.ProcessName));
        Assert.Equal(SourceAppAction.Silent, saved[0].Action);
    }

    [Theory]
    [InlineData("config.json")]
    [InlineData("rules.json")]
    [InlineData("ChromeSwitch.exe")]
    public async Task 导出不能覆盖便携目录中的程序或配置(string name)
    {
        using var dir = new TestTempDirectory();
        var path = dir.FilePath(name);
        var repo = new JsonRuleRepository(dir.FilePath("rules.json"), new HostNameNormalizer());
        const string original = """{"schemaVersion":1,"rules":[]}""";
        await File.WriteAllTextAsync(path, original);
        var export = await repo.ExportRulesAsync(path, CancellationToken.None);
        Assert.Equal("EXPORT_PATH", export.Error?.Code);
        Assert.Equal(original, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task 导入合并保留本地顺序与扩展字段并按条目统计跳过数量()
    {
        using var dir = new TestTempDirectory();
        var path = dir.FilePath("rules.json");
        var incoming = dir.FilePath("backup.json");
        var repo = new JsonRuleRepository(path, new HostNameNormalizer());
        await File.WriteAllTextAsync(path, """
            {"rules":[
              {"host":"a.example","target":{"kind":"chromeProfile","id":"Default"},"local":true},
              {"host":"b.example","target":{"kind":"chromeProfile","id":"Default"}}
            ]}
            """);
        await File.WriteAllTextAsync(incoming, """
            {"rules":[
              {"host":"new.example","pathPrefix":"/文档","target":{"kind":"chromeProfile","id":"Default","extra":9}},
              {"host":"a.example","target":{"kind":"otherBrowser","id":"Firefox"}},
              {"host":"dup.example","target":{"kind":"unknown","id":"none"}},
              {"host":"dup.example","target":{"kind":"chromeProfile","id":"Default"}}
            ]}
            """);
        var result = await repo.ImportRulesAsync(incoming, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(new RuleImportSummary(1, 1, 2), result.Value);
        var saved = (await repo.LoadAsync(CancellationToken.None)).Rules;
        Assert.Equal(["a.example", "b.example", "new.example/文档"], saved.Select(r => r.Pattern));
        Assert.Equal("Firefox", saved[0].Target.Id);
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var rows = doc.RootElement.GetProperty("rules");
        Assert.True(rows[0].GetProperty("local").GetBoolean());
        Assert.Equal(9, rows[2].GetProperty("target").GetProperty("extra").GetInt32());
    }

    [Fact]
    public async Task 显式替换损坏目标时不影响其他规则()
    {
        using var dir = new TestTempDirectory();
        var path = dir.FilePath("rules.json");
        var repo = new JsonRuleRepository(path, new HostNameNormalizer());
        await File.WriteAllTextAsync(path, """
            {"rules":[
              {"host":"a.example","target":{"kind":"chromeProfile","id":"A","id":"B"}},
              {"host":"b.example","target":{"kind":"chromeProfile","id":"Default"}}
            ]}
            """);
        var repair = await repo.UpsertAsync("a.example", Default, CancellationToken.None);
        Assert.True(repair.IsSuccess, repair.Error?.UserMessage);
        var loaded = await repo.LoadAsync(CancellationToken.None);
        Assert.Empty(loaded.Issues);
        Assert.Equal(2, loaded.Rules.Count);
    }
}

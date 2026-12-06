using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class StartupCoordinatorTests
{
    [Fact]
    public async Task 无参数管理不读取配置规则或目录()
    {
        var context = CreateContext();

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Management(),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.ShowManagement, plan.Kind);
        Assert.Equal(0, context.Config.LoadCalls);
        Assert.Equal(0, context.Rules.LoadCalls);
        Assert.Equal(0, context.Catalog.LoadCalls);
        Assert.Empty(context.Resolver.Targets);
    }

    [Fact]
    public async Task 非法网址拒绝且没有目录或启动计划()
    {
        var context = CreateContext();

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Url("file:///C:/test", StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.Reject, plan.Kind);
        Assert.Equal("URL_SCHEME", plan.Error!.Code);
        Assert.Equal(0, context.Config.LoadCalls);
        Assert.Equal(0, context.Rules.LoadCalls);
        Assert.Null(plan.LaunchRequest);
    }

    [Fact]
    public async Task 未命中规则进入独立选号会话()
    {
        var context = CreateContext();

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/a%22b", StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.ShowPicker, plan.Kind);
        Assert.Equal(PickerOrigin.ExternalUrl, plan.Session!.Origin);
        Assert.Equal("https://example.com/a%22b", plan.Session.Url.OriginalText);
        Assert.True(plan.CanRememberHost);
        Assert.Equal(1, context.Catalog.LoadCalls);
    }

    [Fact]
    public async Task 有效Chrome规则静默计划不构建目录()
    {
        var context = CreateContext();
        var target = new OpenTarget(OpenTargetKind.ChromeProfile, "Default");
        context.Rules.LoadResult = RuleReadResult.Success(
            [new DomainRule("example.com", target)]);

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Url("HTTPS://EXAMPLE.COM./a?x=1", StartupSource.RegisteredUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.SilentLaunch, plan.Kind);
        Assert.Equal(LaunchMode.Normal, plan.LaunchRequest!.Mode);
        Assert.Equal("HTTPS://EXAMPLE.COM./a?x=1", plan.LaunchRequest.Url.OriginalText);
        Assert.Equal(target, plan.LaunchRequest.Target.Target);
        Assert.Equal(0, context.Catalog.LoadCalls);
    }

    [Fact]
    public async Task Shift只绕过本次自动规则且不写规则()
    {
        var context = CreateContext();
        context.Rules.LoadResult = RuleReadResult.Success(
            [Rule("example.com", "Default")]);

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/", StartupSource.ManualUrl),
            true,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.ShowPicker, plan.Kind);
        Assert.True(plan.Session!.ForcedByShift);
        Assert.Empty(context.Resolver.Targets);
        Assert.Empty(context.Rules.Upserts);
        Assert.Single(context.Rules.LoadResult.Rules);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task 任一JSON致命错误禁止静默并禁用记住(bool configFatal, bool rulesFatal)
    {
        var context = CreateContext();
        context.Rules.LoadResult = RuleReadResult.Success([Rule("example.com", "Default")]);
        if (configFatal)
        {
            context.Config.LoadResult = ConfigReadResult.Failure(
                new UserError("JSON_INVALID", "config.json 损坏。"));
        }

        if (rulesFatal)
        {
            context.Rules.LoadResult = RuleReadResult.Failure(
                new UserError("JSON_VERSION_FUTURE", "rules.json 版本较新。"));
        }

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/", StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.ShowPicker, plan.Kind);
        Assert.False(plan.CanRememberHost);
        Assert.Empty(context.Resolver.Targets);
        Assert.NotEmpty(plan.Warnings);
    }

    [Fact]
    public async Task 失效规则提示后选号且不自动换目标()
    {
        var context = CreateContext();
        context.Rules.LoadResult = RuleReadResult.Success([Rule("example.com", "Removed")]);
        context.Resolver.Handler = _ => OperationResult<ResolvedLaunchTarget>.Failure(
            new UserError("TARGET_STALE", "目标不存在。"));

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/", StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.ShowPicker, plan.Kind);
        Assert.Contains(plan.Warnings, warning => warning.Code == "RULE_TARGET_STALE");
        Assert.Single(context.Resolver.Targets);
        Assert.Single(context.Rules.LoadResult.Rules);
    }

    [Fact]
    public async Task 管理预览即使有规则也强制选号并携带来源()
    {
        var context = CreateContext();
        context.Rules.LoadResult = RuleReadResult.Success([Rule("example.com", "Default")]);

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/", StartupSource.ManagementPreview),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.ShowPicker, plan.Kind);
        Assert.Equal(PickerOrigin.ManagementPreview, plan.Session!.Origin);
        Assert.Empty(context.Resolver.Targets);
    }

    [Fact]
    public async Task 个别无效规则不阻塞其他主机有效静默规则()
    {
        var context = CreateContext();
        context.Rules.LoadResult = RuleReadResult.Success(
            [Rule("good.example", "Default")],
            [new RuleIssue(0, "RULE_INVALID", "一个无效规则项已跳过。")]);

        var plan = await context.Coordinator.CreatePlanAsync(
            StartupInput.Url("https://good.example/", StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.SilentLaunch, plan.Kind);
        Assert.Equal(0, context.Catalog.LoadCalls);
    }

    [Fact]
    public async Task Chrome自动规则只发现Chrome而不枚举其他浏览器()
    {
        var locator = new FakeChromeLocator();
        var reader = new FakeChromeProfileReader
        {
            Result = CatalogReadResult<ChromeProfile>.Success(
                [new ChromeProfile("Default", "大号", null, null)]),
        };
        var discovery = new FakeOtherBrowserDiscovery();
        var resolver = new OpenTargetResolver(locator, reader, discovery);
        var rules = new FakeRuleRepository
        {
            LoadResult = RuleReadResult.Success([Rule("example.com", "Default")]),
        };
        var catalog = new FakeCatalogService();
        var coordinator = new StartupCoordinator(
            new UrlValidator(new HostNameNormalizer()),
            new FakeConfigRepository(),
            rules,
            new RuleMatcher(),
            resolver,
            catalog);

        var plan = await coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/", StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.SilentLaunch, plan.Kind);
        Assert.Equal(1, locator.Calls);
        Assert.Equal(1, reader.Calls);
        Assert.Equal(0, discovery.Calls);
        Assert.Equal(0, catalog.LoadCalls);
    }

    [Fact]
    public async Task 其他浏览器自动规则不读取ChromeProfile()
    {
        var locator = new FakeChromeLocator();
        var reader = new FakeChromeProfileReader();
        var discovery = new FakeOtherBrowserDiscovery
        {
            Result = CatalogReadResult<OtherBrowser>.Success(
                [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")]),
        };
        var resolver = new OpenTargetResolver(locator, reader, discovery);
        var rules = new FakeRuleRepository
        {
            LoadResult = RuleReadResult.Success(
                [new DomainRule(
                    "example.com",
                    new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"))]),
        };
        var catalog = new FakeCatalogService();
        var coordinator = new StartupCoordinator(
            new UrlValidator(new HostNameNormalizer()),
            new FakeConfigRepository(),
            rules,
            new RuleMatcher(),
            resolver,
            catalog);

        var plan = await coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/", StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.SilentLaunch, plan.Kind);
        Assert.Equal(0, locator.Calls);
        Assert.Equal(0, reader.Calls);
        Assert.Equal(1, discovery.Calls);
        Assert.Equal(0, catalog.LoadCalls);
    }

    private static Context CreateContext()
    {
        var config = new FakeConfigRepository();
        var rules = new FakeRuleRepository();
        var resolver = new FakeTargetResolver();
        var catalog = new FakeCatalogService();
        return new Context(
            new StartupCoordinator(
                new UrlValidator(new HostNameNormalizer()),
                config,
                rules,
                new RuleMatcher(),
                resolver,
                catalog),
            config,
            rules,
            resolver,
            catalog);
    }

    private static DomainRule Rule(string host, string id)
    {
        return new DomainRule(
            host,
            new OpenTarget(OpenTargetKind.ChromeProfile, id));
    }

    private sealed record Context(
        StartupCoordinator Coordinator,
        FakeConfigRepository Config,
        FakeRuleRepository Rules,
        FakeTargetResolver Resolver,
        FakeCatalogService Catalog);
}

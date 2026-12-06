using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class SafetyAndServiceCompletionTests
{
    [Fact]
    public void 原始命令行含注册载荷但参数列表为空时拒绝不一致输入()
    {
        var result = new CommandLineParser().Parse(
            "ChromeSwitch.exe --single-argument https://example.com/",
            []);

        Assert.Equal(StartupInputKind.Invalid, result.Kind);
        Assert.Equal("ARG_FORMAT", result.Error!.Code);
        Assert.Null(result.RawUrl);
    }

    [Theory]
    [InlineData("https://example.com/\0path")]
    [InlineData("https://example.com/\rpath")]
    [InlineData("https://example.com/\tpath")]
    [InlineData("https://example.com/\u0001path")]
    [InlineData("http://127.1/")]
    [InlineData("http://0x7f.1/")]
    [InlineData("http://127.0.1/")]
    public void 控制字符和非四段IPv4均被拒绝(string input)
    {
        var result = new UrlValidator(new HostNameNormalizer()).Validate(input);

        Assert.False(result.IsSuccess);
        Assert.StartsWith("URL_", result.Error!.Code);
    }

    [Fact]
    public void 主机标签和总长度边界按统一规则执行()
    {
        var normalizer = new HostNameNormalizer();
        var longestLabel = new string('a', 63) + ".example";
        var excessiveLabel = new string('a', 64) + ".example";
        var longestTotal = string.Join(
            '.',
            new[]
            {
                new string('a', 63),
                new string('b', 63),
                new string('c', 63),
                new string('d', 61),
            });
        var excessiveTotal = longestTotal + "e";

        Assert.True(normalizer.NormalizeRuleHost(longestLabel).IsSuccess);
        Assert.Equal("URL_HOST", normalizer.NormalizeRuleHost(excessiveLabel).Error!.Code);
        Assert.Equal(253, longestTotal.Length);
        Assert.True(normalizer.NormalizeRuleHost(longestTotal).IsSuccess);
        Assert.Equal("URL_HOST", normalizer.NormalizeRuleHost(excessiveTotal).Error!.Code);
    }

    [Fact]
    public void 默认与边界端口保留原文且非法端口不进入启动()
    {
        var validator = new UrlValidator(new HostNameNormalizer());
        var validUrls = new[]
        {
            "https://example.com:443/a",
            "http://example.com:0/",
            "http://example.com:1/",
            "http://example.com:65535/",
        };
        foreach (var input in validUrls)
        {
            var result = validator.Validate(input);
            Assert.True(result.IsSuccess, result.Error?.UserMessage);
            Assert.Equal(input, result.Value!.OriginalText);
            Assert.Equal("example.com", result.Value.NormalizedHost);
        }

        Assert.False(validator.Validate("http://example.com:65536/").IsSuccess);
    }

    [Fact]
    public void URL错误文案不回显完整敏感查询()
    {
        var result = new UrlValidator(new HostNameNormalizer()).Validate(
            "file:///C:/test.txt?secret-value=不应回显");

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain("secret-value", result.Error!.UserMessage);
        Assert.DoesNotContain("不应回显", result.Error.UserMessage);
        Assert.Matches("[\\p{IsCJKUnifiedIdeographs}]", result.Error.UserMessage);
    }

    [Theory]
    [InlineData("file:///C:/test.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/plain,test")]
    [InlineData("ftp://example.com/")]
    [InlineData("https:///missing-host")]
    [InlineData("https://example.com:bad/")]
    [InlineData("普通文本")]
    [InlineData("https://example.com/\npath")]
    public async Task 非法输入矩阵在启动协调层全部拒绝且无启动请求(string input)
    {
        var config = new FakeConfigRepository();
        var rules = new FakeRuleRepository();
        var resolver = new FakeTargetResolver();
        var coordinator = new StartupCoordinator(
            new UrlValidator(new HostNameNormalizer()),
            config,
            rules,
            new RuleMatcher(),
            resolver,
            new FakeCatalogService());

        var plan = await coordinator.CreatePlanAsync(
            StartupInput.Url(input, StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.Reject, plan.Kind);
        Assert.Null(plan.LaunchRequest);
        Assert.Equal(0, config.LoadCalls);
        Assert.Equal(0, rules.LoadCalls);
        Assert.Empty(resolver.Targets);
    }

    [Theory]
    [InlineData(OpenTargetKind.ChromeProfile, "Default")]
    [InlineData(OpenTargetKind.OtherBrowser, "Firefox")]
    public async Task 隐藏目标仍执行自动规则但不出现在可见列表(OpenTargetKind kind, string id)
    {
        var profiles = CatalogReadResult<ChromeProfile>.Success(
            [new ChromeProfile("Default", "大号", null, null)]);
        var browsers = CatalogReadResult<OtherBrowser>.Success(
            [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")]);
        var locator = new FakeChromeLocator();
        var reader = new FakeChromeProfileReader { Result = profiles };
        var discovery = new FakeOtherBrowserDiscovery { Result = browsers };
        var config = new AppConfig(
            new ChromeDisplayPreferences([], ["Default"]),
            new OtherBrowserDisplayPreferences([], ["Firefox"]));
        var catalog = new CatalogService(locator, reader, discovery).Arrange(
            profiles.Items,
            browsers.Items,
            config);
        Assert.Empty(catalog.VisibleTargets);

        var target = new OpenTarget(kind, id);
        var rules = new FakeRuleRepository
        {
            LoadResult = RuleReadResult.Success([new DomainRule("example.com", target)]),
        };
        var coordinator = new StartupCoordinator(
            new UrlValidator(new HostNameNormalizer()),
            new FakeConfigRepository { LoadResult = ConfigReadResult.Success(config) },
            rules,
            new RuleMatcher(),
            new OpenTargetResolver(locator, reader, discovery),
            new FakeCatalogService());

        var plan = await coordinator.CreatePlanAsync(
            StartupInput.Url("https://example.com/", StartupSource.ManualUrl),
            false,
            CancellationToken.None);

        Assert.Equal(StartupPlanKind.SilentLaunch, plan.Kind);
        Assert.Equal(target, plan.LaunchRequest!.Target.Target);
    }

    [Fact]
    public async Task 其他浏览器失效时真实解析器不换用Chrome或其他浏览器()
    {
        var locator = new FakeChromeLocator();
        var discovery = new FakeOtherBrowserDiscovery
        {
            Result = CatalogReadResult<OtherBrowser>.Success(
                [new OtherBrowser("MSEdge", "Edge", @"C:\Edge\msedge.exe")]),
        };
        var resolver = new OpenTargetResolver(locator, new FakeChromeProfileReader(), discovery);

        var result = await resolver.ResolveAsync(
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("TARGET_STALE", result.Error!.Code);
        Assert.Equal(0, locator.Calls);
        Assert.Equal(1, discovery.Calls);
    }

    [Fact]
    public void 新目录项显示名相同时按稳定ID决胜()
    {
        var service = new CatalogService(
            new FakeChromeLocator(),
            new FakeChromeProfileReader(),
            new FakeOtherBrowserDiscovery());
        var snapshot = service.Arrange(
            [new ChromeProfile("Profile 2", "同名", null, null), new ChromeProfile("Profile 1", "同名", null, null)],
            [],
            AppConfig.Empty);

        Assert.Equal(["Profile 1", "Profile 2"], snapshot.ChromeProfiles.Select(item => item.ProfileId));
    }

    [Fact]
    public void 规则匹配保持其他浏览器类型和ID()
    {
        var target = new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox");
        var result = new RuleMatcher().Match(
            "example.com",
            [new DomainRule("example.com", target)]);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(target, result.Value!.Target);
    }
}

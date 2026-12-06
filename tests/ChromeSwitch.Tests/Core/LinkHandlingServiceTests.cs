using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class LinkHandlingServiceTests
{
    [Fact]
    public async Task 普通记住时先保存再解析并启动原文()
    {
        var context = CreateContext(PickerOrigin.ExternalUrl);
        context.Resolver.Handler = target =>
        {
            Assert.Single(context.Rules.Upserts);
            return OperationResult<ResolvedLaunchTarget>.Success(
                new ResolvedLaunchTarget(target, @"C:\Chrome\chrome.exe"));
        };
        var target = new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1");

        var result = await context.Service.CompleteSelectionAsync(
            context.Session,
            target,
            rememberHost: true,
            LaunchMode.Normal,
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.True(result.Value!.RuleSaved);
        Assert.Equal(PickerOrigin.ExternalUrl, result.Value.Origin);
        Assert.Equal(context.Session.Url.NormalizedHost, context.Rules.Upserts.Single().Host);
        var request = Assert.Single(context.Launcher.Requests);
        Assert.Equal(context.Session.Url.OriginalText, request.Url.OriginalText);
        Assert.Equal(LaunchMode.Normal, request.Mode);
    }

    [Fact]
    public async Task 普通未勾选不修改规则且预览结果携带来源()
    {
        var context = CreateContext(PickerOrigin.ManagementPreview);

        var result = await context.Service.CompleteSelectionAsync(
            context.Session,
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            rememberHost: false,
            LaunchMode.Normal,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.RuleSaved);
        Assert.Equal(PickerOrigin.ManagementPreview, result.Value.Origin);
        Assert.Empty(context.Rules.Upserts);
    }

    [Fact]
    public async Task 无痕即使勾选也不写规则()
    {
        var context = CreateContext(PickerOrigin.ExternalUrl);

        var result = await context.Service.CompleteSelectionAsync(
            context.Session,
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            rememberHost: true,
            LaunchMode.Incognito,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.RuleSaved);
        Assert.Empty(context.Rules.Upserts);
        Assert.Equal(LaunchMode.Incognito, context.Launcher.Requests.Single().Mode);
    }

    [Fact]
    public async Task 规则保存失败保留会话且不解析不启动()
    {
        var context = CreateContext(PickerOrigin.ManagementPreview);
        context.Rules.UpsertHandler = (_, _) => OperationResult<DomainRule>.Failure(
            new UserError("JSON_WRITE", "规则文件无法保存。"));

        var result = await context.Service.CompleteSelectionAsync(
            context.Session,
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            rememberHost: true,
            LaunchMode.Normal,
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_WRITE", result.Error!.Code);
        Assert.Equal("例子.测试", context.Session.Url.OriginalText.Split('/')[2]);
        Assert.Empty(context.Resolver.Targets);
        Assert.Empty(context.Launcher.Requests);
    }

    [Fact]
    public async Task 规则已保存但启动失败有明确区分且不回滚()
    {
        var context = CreateContext(PickerOrigin.ManagementPreview);
        context.Launcher.Result = OperationResult<ProcessLaunchResult>.Failure(
            new UserError("LAUNCH_FAILED", "浏览器进程创建失败。"));

        var result = await context.Service.CompleteSelectionAsync(
            context.Session,
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            rememberHost: true,
            LaunchMode.Normal,
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("LAUNCH_FAILED_RULE_SAVED", result.Error!.Code);
        Assert.Contains("规则已保存", result.Error.UserMessage);
        Assert.Single(context.Rules.Upserts);
        Assert.Single(context.Launcher.Requests);
    }

    [Fact]
    public async Task 保存后目标失效不会自动换目标()
    {
        var context = CreateContext(PickerOrigin.ExternalUrl);
        context.Resolver.Handler = _ => OperationResult<ResolvedLaunchTarget>.Failure(
            new UserError("TARGET_STALE", "目标已卸载。"));

        var result = await context.Service.CompleteSelectionAsync(
            context.Session,
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            rememberHost: true,
            LaunchMode.Normal,
            CancellationToken.None);

        Assert.Equal("TARGET_STALE_RULE_SAVED", result.Error!.Code);
        Assert.Single(context.Resolver.Targets);
        Assert.Empty(context.Launcher.Requests);
    }

    [Fact]
    public async Task 其他浏览器无痕组合在任何写入前拒绝()
    {
        var context = CreateContext(PickerOrigin.ExternalUrl);

        var result = await context.Service.CompleteSelectionAsync(
            context.Session,
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            rememberHost: true,
            LaunchMode.Incognito,
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("LAUNCH_MODE", result.Error!.Code);
        Assert.Empty(context.Rules.Upserts);
        Assert.Empty(context.Resolver.Targets);
        Assert.Empty(context.Launcher.Requests);
    }

    private static Context CreateContext(PickerOrigin origin)
    {
        const string original = "https://例子.测试/a%22b?next=--incognito&x=1";
        var url = new UrlValidator(new HostNameNormalizer()).Validate(original);
        Assert.True(url.IsSuccess, url.Error?.UserMessage);
        var rules = new FakeRuleRepository();
        var resolver = new FakeTargetResolver();
        var launcher = new FakeBrowserLauncher();
        return new Context(
            new LinkHandlingService(rules, resolver, launcher),
            PickerSession.Create(url.Value!, origin, false),
            rules,
            resolver,
            launcher);
    }

    private sealed record Context(
        LinkHandlingService Service,
        PickerSession Session,
        FakeRuleRepository Rules,
        FakeTargetResolver Resolver,
        FakeBrowserLauncher Launcher);
}

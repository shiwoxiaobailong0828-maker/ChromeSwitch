using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class OpenTargetResolverTests
{
    [Fact]
    public async Task Chrome按Profile目录ID重新解析且不依赖可见性()
    {
        var locator = new FakeChromeLocator();
        var reader = new FakeChromeProfileReader
        {
            Result = CatalogReadResult<ChromeProfile>.Success(
                [new ChromeProfile("Profile 1", "小号", null, null)]),
        };
        var other = new FakeOtherBrowserDiscovery();
        var resolver = new OpenTargetResolver(locator, reader, other);
        var target = new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1");

        var result = await resolver.ResolveAsync(target, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(@"C:\Chrome\chrome.exe", result.Value!.ExecutablePath);
        Assert.Equal(target, result.Value.Target);
        Assert.Equal(1, locator.Calls);
        Assert.Equal(1, reader.Calls);
        Assert.Equal(0, other.Calls);
    }

    [Fact]
    public async Task 失效Chrome目标不会换用其他账号或浏览器()
    {
        var reader = new FakeChromeProfileReader
        {
            Result = CatalogReadResult<ChromeProfile>.Success(
                [new ChromeProfile("Default", "大号", null, null)]),
        };
        var other = new FakeOtherBrowserDiscovery();
        var resolver = new OpenTargetResolver(new FakeChromeLocator(), reader, other);

        var result = await resolver.ResolveAsync(
            new OpenTarget(OpenTargetKind.ChromeProfile, "Removed"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("TARGET_STALE", result.Error!.Code);
        Assert.Equal(0, other.Calls);
    }

    [Fact]
    public async Task 其他浏览器只按登记ID重新发现()
    {
        var locator = new FakeChromeLocator();
        var reader = new FakeChromeProfileReader();
        var other = new FakeOtherBrowserDiscovery
        {
            Result = CatalogReadResult<OtherBrowser>.Success(
                [new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe")]),
        };
        var resolver = new OpenTargetResolver(locator, reader, other);

        var result = await resolver.ResolveAsync(
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(@"C:\Firefox\firefox.exe", result.Value!.ExecutablePath);
        Assert.Equal(0, locator.Calls);
        Assert.Equal(0, reader.Calls);
        Assert.Equal(1, other.Calls);
    }

    [Theory]
    [InlineData(@"C:\evil.exe")]
    [InlineData("--user-data-dir=bad")]
    [InlineData("..")]
    public async Task 配置或JSON风格的路径文本不能直接成为启动路径(string id)
    {
        var locator = new FakeChromeLocator();
        var other = new FakeOtherBrowserDiscovery();
        var resolver = new OpenTargetResolver(
            locator,
            new FakeChromeProfileReader(),
            other);

        var result = await resolver.ResolveAsync(
            new OpenTarget(OpenTargetKind.ChromeProfile, id),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("TARGET_INVALID", result.Error!.Code);
        Assert.Equal(0, locator.Calls);
        Assert.Equal(0, other.Calls);
    }

    [Fact]
    public async Task Chrome定位错误原样返回而不伪装成空目录()
    {
        var locator = new FakeChromeLocator
        {
            Result = OperationResult<ChromeInstallation>.Failure(
                new UserError("CHROME_NOT_FOUND", "未找到 Chrome。")),
        };
        var reader = new FakeChromeProfileReader();
        var resolver = new OpenTargetResolver(
            locator,
            reader,
            new FakeOtherBrowserDiscovery());

        var result = await resolver.ResolveAsync(
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            CancellationToken.None);

        Assert.Equal("CHROME_NOT_FOUND", result.Error!.Code);
        Assert.Equal(0, reader.Calls);
    }
}

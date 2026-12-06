using ChromeSwitch.Core.Models;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class ModelContractTests
{
    [Fact]
    public void 启动契约拒绝其他浏览器无痕组合()
    {
        var target = new ResolvedLaunchTarget(
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            @"C:\Browsers\Firefox.exe");
        var url = new ValidatedUrl(
            "https://example.com/",
            new Uri("https://example.com/"),
            "example.com",
            "example.com");

        Assert.Throws<ArgumentException>(() => new LaunchRequest(
            target,
            url,
            LaunchMode.Incognito));
    }

    [Fact]
    public void 每个选号会话都有独立标识和原始地址()
    {
        var url = new ValidatedUrl(
            "https://example.com/a?x=1",
            new Uri("https://example.com/a?x=1"),
            "example.com",
            "example.com");

        var first = PickerSession.Create(url, PickerOrigin.ExternalUrl, false);
        var second = PickerSession.Create(url, PickerOrigin.ExternalUrl, false);

        Assert.NotEqual(first.SessionId, second.SessionId);
        Assert.Same(url, first.Url);
        Assert.Same(url, second.Url);
    }

    [Fact]
    public void 配置集合离开构造边界后不可被外部修改()
    {
        var order = new List<string> { "Default" };
        var preferences = new ChromeDisplayPreferences(order, []);
        order.Add("Profile 1");

        Assert.Single(preferences.Order);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<string>)preferences.Order).Add("Profile 2"));
    }

    [Fact]
    public void 目录服务结果复制警告集合()
    {
        var warnings = new List<UserError> { new("TEST", "测试警告") };
        var result = new CatalogServiceResult(CatalogSnapshot.Empty, warnings);
        warnings.Clear();

        Assert.Single(result.Warnings);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<UserError>)result.Warnings).Clear());
    }

    [Fact]
    public void 操作结果的成功值和错误互斥()
    {
        var success = OperationResult<string>.Success("完成");
        var failure = OperationResult<string>.Failure(
            new UserError("TEST", "测试失败"));

        Assert.True(success.IsSuccess);
        Assert.Equal("完成", success.Value);
        Assert.Null(success.Error);
        Assert.False(failure.IsSuccess);
        Assert.Null(failure.Value);
        Assert.NotNull(failure.Error);
        var emptyMatch = OperationResult<string?>.Success(null);
        Assert.True(emptyMatch.IsSuccess);
        Assert.Null(emptyMatch.Value);
        Assert.Null(emptyMatch.Error);
    }
}

using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class UrlAndHostTests
{
    private readonly HostNameNormalizer _normalizer = new();
    private readonly UrlValidator _validator;

    public UrlAndHostTests()
    {
        _validator = new UrlValidator(_normalizer);
    }

    [Theory]
    [InlineData("HTTP://Example.COM./a?x=1", "example.com")]
    [InlineData("https://例子.测试/", "xn--fsqu00a.xn--0zwm56d")]
    [InlineData("https://xn--fsqu00a.xn--0zwm56d/", "xn--fsqu00a.xn--0zwm56d")]
    [InlineData("https://192.168.001.001:8080/a", "192.168.1.1")]
    [InlineData("https://[2001:0db8:0:0:0:0:0:1]:8443/a", "2001:db8::1")]
    public void 合法网址保留原文并统一主机(string input, string expectedHost)
    {
        var result = _validator.Validate(input);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(input, result.Value!.OriginalText);
        Assert.Equal(expectedHost, result.Value.NormalizedHost);
    }

    [Fact]
    public void 显示主机取真实Uri主机而不是用户信息前缀()
    {
        var result = _validator.Validate("https://google.com@evil.com/path");

        Assert.True(result.IsSuccess);
        Assert.Equal("evil.com", result.Value!.DisplayHost);
        Assert.Equal("evil.com", result.Value.NormalizedHost);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("普通文本")]
    [InlineData("/relative/path")]
    [InlineData("file:///C:/test.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/plain,test")]
    [InlineData("ftp://example.com/file")]
    [InlineData("https:///missing-host")]
    [InlineData("https://example.com:bad/")]
    [InlineData("https://example.com:70000/")]
    [InlineData("https://example.com/\npath")]
    [InlineData("https://example.com/\u007fpath")]
    [InlineData("http://12345/")]
    public void 非法网址被明确拒绝(string? input)
    {
        var result = _validator.Validate(input);

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.StartsWith("URL_", result.Error!.Code);
    }

    [Fact]
    public void 编码引号与开关文本不会改写原文()
    {
        const string input = "https://example.com/a%22b?next=--incognito&x=1|2";

        var result = _validator.Validate(input);

        Assert.True(result.IsSuccess);
        Assert.Equal(input, result.Value!.OriginalText);
    }

    [Theory]
    [InlineData("Example.COM.", "example.com")]
    [InlineData("例子.测试", "xn--fsqu00a.xn--0zwm56d")]
    [InlineData("[2001:0db8::1]", "2001:db8::1")]
    [InlineData("192.168.1.1", "192.168.1.1")]
    public void 规则主机和网址主机采用同一规范(string input, string expected)
    {
        var result = _normalizer.NormalizeRuleHost(input);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("999.1.1.1")]
    [InlineData("example.com/path")]
    [InlineData("example.com:443")]
    [InlineData("example..com")]
    [InlineData("-bad.example")]
    [InlineData("bad_.example")]
    [InlineData("[fe80::1%12]")]
    [InlineData("[2001:db8::1]:443")]
    [InlineData("https://example.com")]
    public void 非法规则主机不会成为匹配键(string input)
    {
        var result = _normalizer.NormalizeRuleHost(input);

        Assert.False(result.IsSuccess);
        Assert.Equal("URL_HOST", result.Error!.Code);
    }
}

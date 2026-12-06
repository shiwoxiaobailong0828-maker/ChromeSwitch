using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class CommandLineTests
{
    private readonly CommandLineParser _parser = new();

    [Fact]
    public void 无用户参数进入管理输入()
    {
        var result = _parser.Parse(
            "\"C:\\Program Files\\Chrome Switch\\ChromeSwitch.exe\"   ",
            []);

        Assert.Equal(StartupInputKind.Management, result.Kind);
        Assert.Null(result.RawUrl);
    }

    [Fact]
    public void 手工模式只接受一个参数()
    {
        var one = _parser.Parse(
            "ChromeSwitch.exe https://example.com/a",
            ["https://example.com/a"]);
        var two = _parser.Parse(
            "ChromeSwitch.exe https://a.example https://b.example",
            ["https://a.example", "https://b.example"]);

        Assert.Equal(StartupInputKind.Url, one.Kind);
        Assert.Equal(StartupSource.ManualUrl, one.Source);
        Assert.Equal("ARG_COUNT", two.Error!.Code);
    }

    [Fact]
    public void 注册模式保留标记后的完整原始载荷()
    {
        const string url = "https://example.com/a b?x=%22&next=--incognito|yes";
        var result = _parser.Parse(
            $"\"C:\\Program Files\\Chrome Switch\\ChromeSwitch.exe\" " +
            $"--single-argument   \"{url}\"   ",
            ["--single-argument", url]);

        Assert.Equal(StartupInputKind.Url, result.Kind);
        Assert.Equal(StartupSource.RegisteredUrl, result.Source);
        Assert.Equal(url, result.RawUrl);
        var validation = new UrlValidator(new HostNameNormalizer()).Validate(result.RawUrl);
        Assert.True(validation.IsSuccess, validation.Error?.UserMessage);
        Assert.Equal(url, validation.Value!.OriginalText);
    }

    [Fact]
    public void 外层引号提前闭合时不盲目剥离()
    {
        var result = _parser.Parse(
            "ChromeSwitch.exe --single-argument " +
            "\"https://a.example\" \"https://b.example\"",
            ["--single-argument", "https://a.example", "https://b.example"]);

        Assert.Equal(StartupInputKind.Url, result.Kind);
        Assert.Equal(
            "\"https://a.example\" \"https://b.example\"",
            result.RawUrl);
        var validation = new UrlValidator(new HostNameNormalizer())
            .Validate(result.RawUrl);
        Assert.False(validation.IsSuccess);
    }

    [Theory]
    [InlineData("ChromeSwitch.exe --single-argument", new string[0])]
    [InlineData("ChromeSwitch.exe --single-argument   ", new string[0])]
    [InlineData(
        "ChromeSwitch.exe --single-argument \"\"",
        new[] { "--single-argument", "" })]
    public void 孤立标记或空载荷被拒绝(string raw, string[] args)
    {
        var result = _parser.Parse(raw, args);

        Assert.Equal(StartupInputKind.Invalid, result.Kind);
        Assert.Equal("ARG_EMPTY", result.Error!.Code);
    }

    [Fact]
    public void 大小写变体和非首位标记不享受注册协议()
    {
        var wrongCase = _parser.Parse(
            "ChromeSwitch.exe --Single-Argument",
            ["--Single-Argument"]);
        var wrongPosition = _parser.Parse(
            "ChromeSwitch.exe https://a.example --single-argument https://b.example",
            ["https://a.example", "--single-argument", "https://b.example"]);
        var equalsForm = _parser.Parse(
            "ChromeSwitch.exe --single-argument=https://a.example",
            ["--single-argument=https://a.example"]);

        Assert.Equal(StartupSource.ManualUrl, wrongCase.Source);
        Assert.Equal("ARG_COUNT", wrongPosition.Error!.Code);
        Assert.Equal(StartupSource.ManualUrl, equalsForm.Source);
    }

    [Fact]
    public void 原始标记与参数列表不一致时安全拒绝()
    {
        var result = _parser.Parse(
            "ChromeSwitch.exe --single-argument https://example.com/",
            ["not-the-marker", "https://example.com/"]);

        Assert.Equal(StartupInputKind.Invalid, result.Kind);
        Assert.Equal("ARG_FORMAT", result.Error!.Code);
    }

    [Fact]
    public void 载荷中的同名标记只作为数据保留()
    {
        const string payload = "https://example.com/a --single-argument b";
        var result = _parser.Parse(
            $"ChromeSwitch.exe --single-argument {payload}",
            ["--single-argument", payload]);

        Assert.Equal(payload, result.RawUrl);
    }

    [Fact]
    public void 原始命令行尾部控制字符不会被当作传输空白删除()
    {
        var result = _parser.Parse(
            "ChromeSwitch.exe --single-argument https://example.com/\r\n",
            ["--single-argument", "https://example.com/"]);

        Assert.EndsWith("\r\n", result.RawUrl);
        var validation = new UrlValidator(new HostNameNormalizer())
            .Validate(result.RawUrl);
        Assert.False(validation.IsSuccess);
    }
}

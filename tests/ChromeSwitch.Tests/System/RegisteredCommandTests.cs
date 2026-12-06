using System.IO;
using ChromeSwitch.SystemLayer.Browsers;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class RegisteredCommandTests
{
    private const string Firefox = @"C:\Program Files\Mozilla Firefox\firefox.exe";
    private const string Other = @"C:\Other Browser\browser.exe";
    private readonly FakeLocalFileSystem _files = new();
    private readonly RegisteredCommandParser _parser;

    public RegisteredCommandTests()
    {
        _files.AddFile(Firefox);
        _files.AddFile(Other);
        _parser = new RegisteredCommandParser(_files);
    }

    [Fact]
    public void 引号命令只提取首对引号内路径()
    {
        var result = _parser.Parse($"\"{Firefox}\" -profile test \"%1\" & cmd.exe");

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(Firefox, result.Value);
    }

    [Fact]
    public void 无引号带空格路径取唯一有效exe并丢弃参数()
    {
        var result = _parser.Parse($"{Firefox} -new-tab https://example.com/");

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(Firefox, result.Value);
    }

    [Fact]
    public void 环境变量展开后仍验证文件存在()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var path = Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe");
        _files.AddFile(path);

        var result = _parser.Parse("\"%ProgramFiles%\\Google\\Chrome\\Application\\chrome.exe\" %1");

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(path, result.Value);
    }

    [Fact]
    public void 多个有效候选因歧义拒绝()
    {
        var result = _parser.Parse($"{Firefox} {Other}");

        Assert.False(result.IsSuccess);
        Assert.Equal("COMMAND_AMBIGUOUS", result.Error!.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative\\firefox.exe")]
    [InlineData("C:\\Firefox\\firefox.txt")]
    [InlineData("C:\\Missing\\firefox.exe")]
    [InlineData("\\\\server\\share\\firefox.exe")]
    [InlineData("\\\\?\\UNC\\server\\share\\firefox.exe")]
    [InlineData("Z:\\mapped\\firefox.exe")]
    [InlineData("C:\\Firefox\\*.exe")]
    [InlineData("%CHROME_SWITCH_UNDEFINED%\\firefox.exe")]
    [InlineData("C:\\Firefox\\firefox.exe\r\ncmd.exe")]
    [InlineData("cmd.exe /c echo safe")]
    public void 非法登记命令全部拒绝(string? command)
    {
        _files.AddFile(@"Z:\mapped\firefox.exe");

        var result = _parser.Parse(command);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public void 映射网络驱动器在文件存在性检查前即被拒绝()
    {
        const string networkPath = @"Z:\mapped\firefox.exe";
        _files.AddFile(networkPath);

        var result = _parser.Parse(networkPath);

        Assert.False(result.IsSuccess);
        Assert.Empty(_files.FileCheckPaths);
    }
}

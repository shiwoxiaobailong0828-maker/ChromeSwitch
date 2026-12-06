using System.ComponentModel;
using System.IO;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Paths;
using ChromeSwitch.SystemLayer.Processes;
using ChromeSwitch.SystemLayer.Settings;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class BrowserLauncherTests
{
    private const string Chrome = @"C:\Chrome\chrome.exe";
    private const string Firefox = @"C:\Firefox\firefox.exe";
    private const string Self = @"C:\App\ChromeSwitch.exe";
    private const string Url = "https://example.com/a%22b?next=--incognito&x=1|2";

    [Fact]
    public void Chrome普通启动逐项传参且不使用拼接Arguments()
    {
        var context = CreateContext();
        var request = CreateRequest(OpenTargetKind.ChromeProfile, "Profile 1", Chrome, LaunchMode.Normal);

        var result = context.Launcher.Launch(request);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        var start = Assert.Single(context.Process.Requests);
        Assert.Equal(Chrome, start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.Equal(string.Empty, start.Arguments);
        Assert.Equal(@"C:\Chrome", start.WorkingDirectory);
        Assert.Equal(
            [$"--profile-directory=Profile 1", Url],
            start.ArgumentList.ToArray());
        Assert.Equal(4321, result.Value!.ProcessId);
    }

    [Fact]
    public void Chrome无痕仅在Profile参数后增加独立开关()
    {
        var context = CreateContext();
        var request = CreateRequest(OpenTargetKind.ChromeProfile, "Profile 1", Chrome, LaunchMode.Incognito);

        var result = context.Launcher.Launch(request);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(
            ["--profile-directory=Profile 1", "--incognito", Url],
            context.Process.Requests.Single().ArgumentList.ToArray());
    }

    [Fact]
    public void 其他浏览器只接收原始URL一个参数()
    {
        var context = CreateContext();
        var request = CreateRequest(OpenTargetKind.OtherBrowser, "Firefox", Firefox, LaunchMode.Normal);

        var result = context.Launcher.Launch(request);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal([Url], context.Process.Requests.Single().ArgumentList.ToArray());
    }

    [Theory]
    [InlineData(@"relative\browser.exe")]
    [InlineData(@"C:\Missing\browser.exe")]
    [InlineData(@"\\server\share\browser.exe")]
    [InlineData(@"Z:\mapped\browser.exe")]
    public void 非法或网络可执行路径不会创建进程(string path)
    {
        var context = CreateContext();
        if (!path.Contains("Missing", StringComparison.OrdinalIgnoreCase))
        {
            context.Files.AddFile(path);
        }

        var request = CreateRequest(OpenTargetKind.OtherBrowser, "Firefox", path, LaunchMode.Normal);

        var result = context.Launcher.Launch(request);

        Assert.False(result.IsSuccess);
        Assert.Empty(context.Process.Requests);
    }

    [Fact]
    public void 指向ChromeSwitch自身时拒绝递归()
    {
        var context = CreateContext();
        var request = CreateRequest(OpenTargetKind.ChromeProfile, "Default", Self, LaunchMode.Normal);

        var result = context.Launcher.Launch(request);

        Assert.False(result.IsSuccess);
        Assert.Equal("LAUNCH_TARGET_INVALID", result.Error!.Code);
        Assert.Empty(context.Process.Requests);
    }

    [Fact]
    public void 非http网址在启动前复核中被拒绝()
    {
        var context = CreateContext();
        var request = new LaunchRequest(
            new ResolvedLaunchTarget(
                new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
                Firefox),
            new ValidatedUrl(
                "file:///C:/test.txt",
                new Uri("file:///C:/test.txt"),
                string.Empty,
                string.Empty),
            LaunchMode.Normal);

        var result = context.Launcher.Launch(request);

        Assert.False(result.IsSuccess);
        Assert.Equal("LAUNCH_URL_INVALID", result.Error!.Code);
        Assert.Empty(context.Process.Requests);
    }

    [Fact]
    public void 进程创建失败只返回中文错误不回退其他目标()
    {
        var context = CreateContext();
        context.Process.Exception = new Win32Exception("合成启动失败");
        var request = CreateRequest(OpenTargetKind.ChromeProfile, "Default", Chrome, LaunchMode.Normal);

        var result = context.Launcher.Launch(request);

        Assert.False(result.IsSuccess);
        Assert.Equal("LAUNCH_FAILED", result.Error!.Code);
        Assert.Contains("未改用其他目标", result.Error.UserMessage);
        Assert.Single(context.Process.Requests);
    }

    [Fact]
    public void 设置页只有固定无参Shell入口()
    {
        var process = new FakeProcessStarter();
        var opener = new WindowsSettingsOpener(process);

        var result = opener.OpenDefaultApps();

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        var start = Assert.Single(process.Requests);
        Assert.Equal("ms-settings:defaultapps", start.FileName);
        Assert.True(start.UseShellExecute);
        Assert.Empty(start.ArgumentList);
        Assert.Equal(string.Empty, start.Arguments);
    }

    [Fact]
    public void 设置页失败不会回退打开其他URI()
    {
        var process = new FakeProcessStarter { Exception = new Win32Exception("合成失败") };
        var opener = new WindowsSettingsOpener(process);

        var result = opener.OpenDefaultApps();

        Assert.False(result.IsSuccess);
        Assert.Equal("SETTINGS_OPEN_FAILED", result.Error!.Code);
        Assert.Single(process.Requests);
    }

    private static Context CreateContext()
    {
        var process = new FakeProcessStarter();
        var files = new FakeLocalFileSystem();
        files.AddFile(Chrome);
        files.AddFile(Firefox);
        files.AddFile(Self);
        return new Context(
            new BrowserLauncher(
                process,
                files,
                new PortablePathProvider(Self),
                new UrlValidator(new HostNameNormalizer())),
            process,
            files);
    }

    private static LaunchRequest CreateRequest(
        OpenTargetKind kind,
        string id,
        string executablePath,
        LaunchMode mode)
    {
        var validated = new UrlValidator(new HostNameNormalizer()).Validate(Url);
        Assert.True(validated.IsSuccess, validated.Error?.UserMessage);
        return new LaunchRequest(
            new ResolvedLaunchTarget(new OpenTarget(kind, id), executablePath),
            validated.Value!,
            mode);
    }

    private sealed record Context(
        BrowserLauncher Launcher,
        FakeProcessStarter Process,
        FakeLocalFileSystem Files);
}

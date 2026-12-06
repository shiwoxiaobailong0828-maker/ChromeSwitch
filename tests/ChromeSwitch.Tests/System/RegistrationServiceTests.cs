using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Paths;
using ChromeSwitch.SystemLayer.Registration;
using Microsoft.Win32;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class RegistrationServiceTests
{
    [Fact]
    public void 注册写入精确白名单且RegisteredApplications最后提交()
    {
        var context = RegistrationTestContext.Create();

        var result = context.Service.Register(RegistrationTestContext.Exe);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.True(result.Value!.Changed);
        var writes = context.Registry.Operations.Where(operation => operation.Action == "Set").ToArray();
        Assert.Equal(13, writes.Length);
        var commit = writes[^1];
        Assert.Equal(RegistrationTestContext.RegisteredApplications, commit.Path);
        Assert.Equal("ChromeSwitch", commit.ValueName);
        Assert.Equal(RegistrationTestContext.CapabilityReference, ReadData(context, commit.Path, commit.ValueName));
        Assert.All(writes, write => Assert.Equal(RegistryValueKind.String, write.Kind));
        Assert.All(context.Registry.Operations, operation =>
        {
            Assert.Equal(RegistryHive.CurrentUser, operation.Hive);
            Assert.Equal(RegistryView.Default, operation.View);
        });

        context.AssertValue(RegistrationTestContext.Client, null, "ChromeSwitch");
        context.AssertValue(
            RegistrationTestContext.Client + @"\DefaultIcon",
            null,
            $"\"{RegistrationTestContext.Exe}\",0");
        context.AssertValue(
            RegistrationTestContext.Client + @"\Capabilities",
            "ApplicationName",
            "ChromeSwitch");
        context.AssertValue(
            RegistrationTestContext.Client + @"\Capabilities",
            "ApplicationDescription",
            "在本机 Chrome Profile 或其他浏览器之间分流 http/https 链接");
        context.AssertValue(
            RegistrationTestContext.Client + @"\Capabilities",
            "ApplicationIcon",
            $"\"{RegistrationTestContext.Exe}\",0");
        context.AssertValue(
            RegistrationTestContext.Client + @"\Capabilities\URLAssociations",
            "http",
            "ChromeSwitchURL");
        context.AssertValue(
            RegistrationTestContext.Client + @"\Capabilities\URLAssociations",
            "https",
            "ChromeSwitchURL");
        context.AssertValue(
            RegistrationTestContext.Client + @"\shell\open\command",
            null,
            $"\"{RegistrationTestContext.Exe}\" --single-argument %1");
        context.AssertValue(RegistrationTestContext.ProgId, null, "ChromeSwitch URL");
        context.AssertValue(RegistrationTestContext.ProgId, "URL Protocol", string.Empty);
        context.AssertValue(
            RegistrationTestContext.ProgId + @"\shell\open\command",
            null,
            $"\"{RegistrationTestContext.Exe}\" --single-argument %1");
        Assert.False(context.Registry.KeyExists(
            RegistryHive.CurrentUser,
            RegistryView.Default,
            RegistrationTestContext.Client + @"\Capabilities\FileAssociations"));
    }

    [Fact]
    public void 重复注册幂等且不追加无关写入()
    {
        var context = RegistrationTestContext.Create();
        Assert.True(context.Service.Register(RegistrationTestContext.Exe).IsSuccess);
        context.Registry.ClearOperations();

        var result = context.Service.Register(RegistrationTestContext.Exe);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.False(result.Value!.Changed);
        Assert.DoesNotContain(context.Registry.Operations, operation =>
            operation.Action is "Set" or "Create" or "DeleteKey" or "DeleteValue");
    }

    [Fact]
    public void 完整状态与移动后的路径变化检测()
    {
        var context = RegistrationTestContext.Create();
        Assert.True(context.Service.Register(RegistrationTestContext.Exe).IsSuccess);

        var current = context.Service.GetStatus(RegistrationTestContext.Exe);
        const string movedExe = @"D:\新位置\ChromeSwitch.exe";
        var movedFiles = new FakeLocalFileSystem();
        movedFiles.AddFile(movedExe);
        var movedService = new WindowsRegistrationService(
            context.Registry,
            movedFiles,
            new PortablePathProvider(movedExe));
        var different = movedService.GetStatus(movedExe);

        Assert.Equal(RegistrationState.RegisteredCurrent, current.State);
        Assert.Equal(RegistrationState.RegisteredDifferentPath, different.State);
        Assert.Equal("程序位置已变化，请重新注册", different.UserMessage);
    }

    [Fact]
    public void 未注册不完整和读取失败状态明确区分()
    {
        var context = RegistrationTestContext.Create();
        var empty = context.Service.GetStatus(RegistrationTestContext.Exe);
        Assert.Equal(RegistrationState.NotRegistered, empty.State);

        Assert.True(context.Service.Register(RegistrationTestContext.Exe).IsSuccess);
        context.Seed(
            RegistrationTestContext.Client + @"\Capabilities\URLAssociations",
            "https",
            "WrongProgId");
        var incomplete = context.Service.GetStatus(RegistrationTestContext.Exe);
        Assert.Equal(RegistrationState.IncompleteOrConflict, incomplete.State);

        context.Registry.FailOperation = operation => operation.Action == "Open";
        var failed = context.Service.GetStatus(RegistrationTestContext.Exe);
        Assert.Equal(RegistrationState.ReadFailed, failed.State);
    }

    [Fact]
    public void 当前路径不是便携路径提供者的真实exe时拒绝注册()
    {
        var context = RegistrationTestContext.Create();
        context.Files.AddFile(@"C:\Other\ChromeSwitch.exe");

        var result = context.Service.Register(@"C:\Other\ChromeSwitch.exe");

        Assert.False(result.IsSuccess);
        Assert.Equal("REG_PATH", result.Error!.Code);
        Assert.DoesNotContain(context.Registry.Operations, operation => operation.Action == "Set");
    }

    [Fact]
    public void 相对程序路径不会被误判为当前有效注册()
    {
        var context = RegistrationTestContext.Create();
        Assert.True(context.Service.Register(RegistrationTestContext.Exe).IsSuccess);
        var icon = "\"ChromeSwitch.exe\",0";
        var command = "\"ChromeSwitch.exe\" --single-argument %1";
        context.Seed(RegistrationTestContext.Client + @"\DefaultIcon", null, icon);
        context.Seed(RegistrationTestContext.Client + @"\Capabilities", "ApplicationIcon", icon);
        context.Seed(RegistrationTestContext.Client + @"\shell\open\command", null, command);
        context.Seed(RegistrationTestContext.ProgId + @"\DefaultIcon", null, icon);
        context.Seed(RegistrationTestContext.ProgId + @"\shell\open\command", null, command);

        var status = context.Service.GetStatus(RegistrationTestContext.Exe);

        Assert.Equal(RegistrationState.IncompleteOrConflict, status.State);
    }

    private static object? ReadData(
        RegistrationTestContext context,
        string path,
        string? name)
    {
        return context.Registry.ReadValue(
            RegistryHive.CurrentUser,
            RegistryView.Default,
            path,
            name)?.Data;
    }
}

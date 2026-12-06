using Microsoft.Win32;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class RegistrationCleanupTests
{
    [Fact]
    public void 清理仅删除自有值并保留未知值子键和其他应用()
    {
        var context = RegistrationTestContext.Create();
        Assert.True(context.Service.Register(RegistrationTestContext.Exe).IsSuccess);
        context.Seed(RegistrationTestContext.Client, "UnknownValue", "保留");
        context.Seed(RegistrationTestContext.Client + @"\Custom", "Data", "保留");
        context.Seed(RegistrationTestContext.RegisteredApplications, "OtherApp", "OtherCapabilities");

        var result = context.Service.Cleanup();

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.True(result.Value!.Changed);
        Assert.Contains("存在非本程序数据", result.Value.UserMessage);
        context.AssertValue(RegistrationTestContext.Client, "UnknownValue", "保留");
        context.AssertValue(RegistrationTestContext.Client + @"\Custom", "Data", "保留");
        context.AssertValue(RegistrationTestContext.RegisteredApplications, "OtherApp", "OtherCapabilities");
        context.AssertNoValue(RegistrationTestContext.Client, null);
        context.AssertNoValue(
            RegistrationTestContext.Client + @"\Capabilities\URLAssociations",
            "http");
        context.AssertNoValue(RegistrationTestContext.RegisteredApplications, "ChromeSwitch");
        context.AssertNoValue(RegistrationTestContext.ProgId, null);
        Assert.False(context.Registry.KeyExists(
            RegistryHive.CurrentUser,
            RegistryView.Default,
            RegistrationTestContext.ProgId + @"\DefaultIcon"));
    }

    [Fact]
    public void 连续清理两次幂等且不删除父级其他应用值()
    {
        var context = RegistrationTestContext.Create();
        Assert.True(context.Service.Register(RegistrationTestContext.Exe).IsSuccess);
        Assert.True(context.Service.Cleanup().IsSuccess);
        context.Seed(RegistrationTestContext.RegisteredApplications, "OtherApp", "OtherCapabilities");
        context.Registry.ClearOperations();

        var result = context.Service.Cleanup();

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.False(result.Value!.Changed);
        context.AssertValue(RegistrationTestContext.RegisteredApplications, "OtherApp", "OtherCapabilities");
        Assert.DoesNotContain(context.Registry.Operations, operation =>
            operation.Action is "Set" or "DeleteValue" or "DeleteKey");
    }

    [Fact]
    public void 身份冲突分支完整保留且错误RegisteredApplications值不删除()
    {
        var context = RegistrationTestContext.Create();
        context.Seed(RegistrationTestContext.Client, null, "Other Browser");
        context.Seed(RegistrationTestContext.Client + @"\Custom", "Data", "保留");
        context.Seed(
            RegistrationTestContext.RegisteredApplications,
            "ChromeSwitch",
            42,
            RegistryValueKind.DWord);

        var result = context.Service.Cleanup();

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Contains("存在非本程序数据", result.Value!.UserMessage);
        context.AssertValue(RegistrationTestContext.Client, null, "Other Browser");
        context.AssertValue(RegistrationTestContext.Client + @"\Custom", "Data", "保留");
        context.AssertValue(
            RegistrationTestContext.RegisteredApplications,
            "ChromeSwitch",
            42,
            RegistryValueKind.DWord);
    }

    [Fact]
    public void 清理中途失败恢复已删除的自有值和空键()
    {
        var context = RegistrationTestContext.Create();
        Assert.True(context.Service.Register(RegistrationTestContext.Exe).IsSuccess);
        context.Registry.FailOperation = operation =>
            operation.Action == "DeleteValue" &&
            operation.Path == RegistrationTestContext.ProgId &&
            operation.ValueName == "URL Protocol";

        var result = context.Service.Cleanup();

        Assert.False(result.IsSuccess);
        Assert.Equal("REG_CLEANUP_FAILED", result.Error!.Code);
        context.AssertValue(RegistrationTestContext.Client, null, "ChromeSwitch");
        context.AssertValue(
            RegistrationTestContext.Client + @"\Capabilities\URLAssociations",
            "http",
            "ChromeSwitchURL");
        context.AssertValue(RegistrationTestContext.ProgId, null, "ChromeSwitch URL");
        context.AssertValue(RegistrationTestContext.ProgId, "URL Protocol", string.Empty);
        Assert.True(context.Registry.KeyExists(
            RegistryHive.CurrentUser,
            RegistryView.Default,
            RegistrationTestContext.ProgId + @"\DefaultIcon"));
    }

    [Fact]
    public void 身份缺失时不会删除无法确认归属的已知名称值()
    {
        var context = RegistrationTestContext.Create();
        var iconPath = RegistrationTestContext.Client + @"\DefaultIcon";
        context.Seed(iconPath, null, @"C:\Other\Other.exe,0");

        var result = context.Service.Cleanup();

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.False(result.Value!.Changed);
        Assert.Contains("存在非本程序数据", result.Value.UserMessage);
        context.AssertValue(iconPath, null, @"C:\Other\Other.exe,0");
    }
}

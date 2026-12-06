using Microsoft.Win32;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class RegistrationRollbackTests
{
    [Fact]
    public void 最后提交失败按逆序恢复新值和原类型()
    {
        var context = RegistrationTestContext.Create();
        context.Seed(
            RegistrationTestContext.Client + @"\Capabilities",
            "ApplicationDescription",
            42,
            RegistryValueKind.DWord);
        context.Registry.FailOperation = operation =>
            operation.Action == "Set" &&
            operation.Path == RegistrationTestContext.RegisteredApplications;

        var result = context.Service.Register(RegistrationTestContext.Exe);

        Assert.False(result.IsSuccess);
        Assert.Equal("REG_FAILED", result.Error!.Code);
        context.AssertValue(
            RegistrationTestContext.Client + @"\Capabilities",
            "ApplicationDescription",
            42,
            RegistryValueKind.DWord);
        context.AssertNoValue(RegistrationTestContext.Client, null);
        context.AssertNoValue(RegistrationTestContext.ProgId, null);
        context.AssertNoValue(RegistrationTestContext.RegisteredApplications, "ChromeSwitch");
        Assert.False(context.Registry.KeyExists(
            RegistryHive.CurrentUser,
            RegistryView.Default,
            RegistrationTestContext.Client + @"\DefaultIcon"));
    }

    [Fact]
    public void 回滚失败会明确报告而不扩大写入范围()
    {
        var context = RegistrationTestContext.Create();
        context.Seed(
            RegistrationTestContext.Client + @"\Capabilities",
            "ApplicationDescription",
            "旧描述");
        var commitAttempted = false;
        context.Registry.FailOperation = operation =>
        {
            if (operation.Action == "Set" &&
                operation.Path == RegistrationTestContext.RegisteredApplications)
            {
                commitAttempted = true;
                return true;
            }

            return commitAttempted &&
                   operation.Action == "Set" &&
                   operation.ValueName == "ApplicationDescription";
        };

        var result = context.Service.Register(RegistrationTestContext.Exe);

        Assert.False(result.IsSuccess);
        Assert.Equal("REG_ROLLBACK_FAILED", result.Error!.Code);
        Assert.All(context.Registry.Operations, operation =>
            Assert.Equal(RegistryHive.CurrentUser, operation.Hive));
    }

    [Fact]
    public void 身份冲突在任何写入前停止()
    {
        var context = RegistrationTestContext.Create();
        context.Seed(RegistrationTestContext.Client, null, "Other Browser");

        var result = context.Service.Register(RegistrationTestContext.Exe);

        Assert.False(result.IsSuccess);
        Assert.Equal("REG_CONFLICT", result.Error!.Code);
        Assert.DoesNotContain(context.Registry.Operations, operation =>
            operation.Action is "Set" or "Create" or "DeleteKey" or "DeleteValue");
        context.AssertValue(RegistrationTestContext.Client, null, "Other Browser");
    }
}

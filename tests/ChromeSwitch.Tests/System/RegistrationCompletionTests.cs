using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Paths;
using ChromeSwitch.SystemLayer.Registration;
using Microsoft.Win32;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class RegistrationCompletionTests
{
    private static readonly (string Path, string? Name)[] ExpectedValues =
    [
        (RegistrationTestContext.Client, null),
        (RegistrationTestContext.Client + @"\DefaultIcon", null),
        (RegistrationTestContext.Client + @"\Capabilities", "ApplicationName"),
        (RegistrationTestContext.Client + @"\Capabilities", "ApplicationDescription"),
        (RegistrationTestContext.Client + @"\Capabilities", "ApplicationIcon"),
        (RegistrationTestContext.Client + @"\Capabilities\URLAssociations", "http"),
        (RegistrationTestContext.Client + @"\Capabilities\URLAssociations", "https"),
        (RegistrationTestContext.Client + @"\shell\open\command", null),
        (RegistrationTestContext.ProgId, null),
        (RegistrationTestContext.ProgId, "URL Protocol"),
        (RegistrationTestContext.ProgId + @"\DefaultIcon", null),
        (RegistrationTestContext.ProgId + @"\shell\open\command", null),
        (RegistrationTestContext.RegisteredApplications, "ChromeSwitch"),
    ];

    [Fact]
    public void 所有注册变更的路径值名类型都是精确白名单()
    {
        var context = RegistrationTestContext.Create();

        var result = context.Service.Register(RegistrationTestContext.Exe);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        var writes = context.Registry.Operations.Where(operation => operation.Action == "Set").ToArray();
        Assert.Equal(
            ExpectedValues.OrderBy(item => item.Path).ThenBy(item => item.Name),
            writes.Select(write => (write.Path, write.ValueName))
                .OrderBy(item => item.Path)
                .ThenBy(item => item.ValueName));
        Assert.All(writes, write => Assert.Equal(RegistryValueKind.String, write.Kind));
        Assert.All(
            context.Registry.Operations.Where(operation =>
                operation.Action is "Set" or "Create" or "DeleteKey" or "DeleteValue"),
            AssertAllowedMutation);
        context.AssertValue(
            RegistrationTestContext.ProgId + @"\DefaultIcon",
            null,
            $"\"{RegistrationTestContext.Exe}\",0");
        Assert.Equal(RegistrationTestContext.RegisteredApplications, writes[^1].Path);
    }

    [Theory]
    [InlineData(RegistryHive.LocalMachine, RegistrationTestContext.Client, null)]
    [InlineData(RegistryHive.CurrentUser, @"Software\Classes\http", null)]
    [InlineData(RegistryHive.CurrentUser, @"Software\Classes\https", null)]
    [InlineData(RegistryHive.CurrentUser, @"Software\Classes\OtherProgId", null)]
    [InlineData(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "ChromeSwitch")]
    [InlineData(
        RegistryHive.CurrentUser,
        @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice",
        "ProgId")]
    [InlineData(RegistryHive.CurrentUser, @"Software\WOW6432Node\Clients\StartMenuInternet\ChromeSwitch", null)]
    public void 白名单断言必定拒绝越权合成写操作(RegistryHive hive, string path, string? name)
    {
        var operation = new RegistryOperation("Set", hive, RegistryView.Default, path, name, RegistryValueKind.String);

        var failure = Record.Exception(() => AssertAllowedMutation(operation));
        Assert.NotNull(failure);
    }

    [Fact]
    public void 十三个值逐点写入失败都回滚且不留下半成品()
    {
        for (var failureIndex = 1; failureIndex <= ExpectedValues.Length; failureIndex++)
        {
            var context = RegistrationTestContext.Create();
            var setCount = 0;
            var currentFailure = failureIndex;
            context.Registry.FailOperation = operation =>
                operation.Action == "Set" && ++setCount == currentFailure;

            var result = context.Service.Register(RegistrationTestContext.Exe);

            Assert.False(result.IsSuccess, $"第 {failureIndex} 个值写入应失败");
            Assert.Equal("REG_FAILED", result.Error!.Code);
            foreach (var expected in ExpectedValues)
            {
                Assert.Null(context.Registry.ReadValue(
                    RegistryHive.CurrentUser,
                    RegistryView.Default,
                    expected.Path,
                    expected.Name));
            }

            Assert.All(
                context.Registry.Operations.Where(operation =>
                    operation.Action is "Set" or "Create" or "DeleteKey" or "DeleteValue"),
                AssertAllowedMutation);
        }
    }

    [Fact]
    public void 缺失标准父键时安全失败而不是创建白名单外祖先键()
    {
        var registry = new FakeRegistryBackend();
        var files = new FakeLocalFileSystem();
        files.AddFile(RegistrationTestContext.Exe);
        var service = new WindowsRegistrationService(
            registry,
            files,
            new PortablePathProvider(RegistrationTestContext.Exe));

        var result = service.Register(RegistrationTestContext.Exe);

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(registry.Operations, operation => operation.Action == "Create");
        Assert.DoesNotContain(registry.Operations, operation => operation.Action == "Set");
    }

    [Fact]
    public void 移动后重新注册更新全部图标和命令且移除旧路径()
    {
        var context = RegistrationTestContext.Create();
        Assert.True(context.Service.Register(RegistrationTestContext.Exe).IsSuccess);
        const string moved = @"D:\新的 位置\ChromeSwitch.exe";
        var files = new FakeLocalFileSystem();
        files.AddFile(moved);
        var service = new WindowsRegistrationService(
            context.Registry,
            files,
            new PortablePathProvider(moved));

        var result = service.Register(moved);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        var icon = $"\"{moved}\",0";
        var command = $"\"{moved}\" --single-argument %1";
        context.AssertValue(RegistrationTestContext.Client + @"\DefaultIcon", null, icon);
        context.AssertValue(RegistrationTestContext.Client + @"\Capabilities", "ApplicationIcon", icon);
        context.AssertValue(RegistrationTestContext.ProgId + @"\DefaultIcon", null, icon);
        context.AssertValue(RegistrationTestContext.Client + @"\shell\open\command", null, command);
        context.AssertValue(RegistrationTestContext.ProgId + @"\shell\open\command", null, command);
        Assert.DoesNotContain(context.Registry.Operations, operation =>
        {
            var current = context.Registry.ReadValue(
                operation.Hive,
                operation.View,
                operation.Path,
                operation.ValueName)?.Data;
            return operation.Action == "Set" &&
                   operation.ValueName is null &&
                   Equals(current, RegistrationTestContext.Exe);
        });
        Assert.Equal(RegistrationState.RegisteredCurrent, service.GetStatus(moved).State);
    }

    private static void AssertAllowedMutation(RegistryOperation operation)
    {
        Assert.Equal(RegistryHive.CurrentUser, operation.Hive);
        Assert.Equal(RegistryView.Default, operation.View);
        if (operation.Action == "Set")
        {
            Assert.Contains((operation.Path, operation.ValueName), ExpectedValues);
            Assert.Equal(RegistryValueKind.String, operation.Kind);
            return;
        }

        if (operation.Action == "DeleteValue")
        {
            Assert.Contains((operation.Path, operation.ValueName), ExpectedValues);
            return;
        }

        var ownKey = operation.Path.Equals(
            RegistrationTestContext.Client,
            StringComparison.OrdinalIgnoreCase) ||
            operation.Path.StartsWith(
                RegistrationTestContext.Client + "\\",
                StringComparison.OrdinalIgnoreCase) ||
            operation.Path.Equals(
                RegistrationTestContext.ProgId,
                StringComparison.OrdinalIgnoreCase) ||
            operation.Path.StartsWith(
                RegistrationTestContext.ProgId + "\\",
                StringComparison.OrdinalIgnoreCase);
        Assert.True(ownKey, $"越权注册表变更：{operation.Hive}\\{operation.Path}");
    }
}

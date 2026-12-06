using System.IO;
using ChromeSwitch.SystemLayer.Input;
using ChromeSwitch.SystemLayer.Paths;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class PortableAndKeyboardTests
{
    [Fact]
    public void 便携路径始终来自注入的当前exe路径()
    {
        using var directory = new TestTempDirectory();
        var exe = Path.Combine(directory.Path, "便携 目录", "ChromeSwitch.exe");

        var provider = new PortablePathProvider(exe);

        var expectedDirectory = Path.GetDirectoryName(exe)!;
        Assert.Equal(Path.GetFullPath(exe), provider.ExecutablePath);
        Assert.Equal(Path.Combine(expectedDirectory, "config.json"), provider.ConfigPath);
        Assert.Equal(Path.Combine(expectedDirectory, "rules.json"), provider.RulesPath);
        Assert.Equal(expectedDirectory, Path.GetDirectoryName(provider.ConfigPath));
        Assert.Equal(expectedDirectory, Path.GetDirectoryName(provider.RulesPath));
    }

    [Theory]
    [InlineData(0xA0)]
    [InlineData(0xA1)]
    public void 任一侧Shift高位都视为按下(int pressedKey)
    {
        var keyboard = new WindowsKeyboardState(
            key => key == pressedKey ? unchecked((short)0x8000) : (short)0);

        Assert.True(keyboard.IsShiftPressed());
    }

    [Fact]
    public void Shift低位的历史按键标记不算当前按下()
    {
        var keyboard = new WindowsKeyboardState(_ => 1);

        Assert.False(keyboard.IsShiftPressed());
    }

    [Fact]
    public void Shift状态由调用方快照而不是全局保存()
    {
        var current = (short)0;
        var keyboard = new WindowsKeyboardState(_ => current);

        var snapshot = keyboard.IsShiftPressed();
        current = unchecked((short)0x8000);

        Assert.False(snapshot);
        Assert.True(keyboard.IsShiftPressed());
    }

    [Fact]
    public void 映射网络目录在目录存在性检查前即被拒绝()
    {
        var files = new FakeLocalFileSystem();
        files.AddDirectory(@"Z:\mapped");
        var validator = new ChromeSwitch.SystemLayer.Files.LocalPathValidator(files);

        var valid = validator.TryGetLocalDirectory(@"Z:\mapped", out _);

        Assert.False(valid);
        Assert.Empty(files.DirectoryCheckPaths);
    }
}

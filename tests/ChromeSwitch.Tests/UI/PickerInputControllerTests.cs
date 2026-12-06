using ChromeSwitch.UI.Input;
using System.Windows.Input;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

public sealed class PickerInputControllerTests
{
    [Theory]
    [InlineData(Key.D1, 1)]
    [InlineData(Key.D9, 9)]
    [InlineData(Key.NumPad1, 1)]
    [InlineData(Key.NumPad9, 9)]
    public void 主键盘和小键盘映射相同编号(Key key, int number)
    {
        var action = PickerInputController.Resolve(key, false, false);

        Assert.Equal(PickerInputKind.Number, action.Kind);
        Assert.Equal(number, action.Number);
        Assert.False(action.Incognito);
    }

    [Fact]
    public void Ctrl数字映射无痕()
    {
        var action = PickerInputController.Resolve(Key.D2, true, false);

        Assert.Equal(2, action.Number);
        Assert.True(action.Incognito);
    }

    [Theory]
    [InlineData(Key.Tab, false, 2)]
    [InlineData(Key.Tab, true, 3)]
    [InlineData(Key.Right, false, 2)]
    [InlineData(Key.Down, false, 2)]
    [InlineData(Key.Left, false, 3)]
    [InlineData(Key.Up, false, 3)]
    [InlineData(Key.Enter, false, 4)]
    [InlineData(Key.Escape, false, 5)]
    public void 导航确认取消映射完整(
        Key key,
        bool shift,
        int expected)
    {
        Assert.Equal(
            (PickerInputKind)expected,
            PickerInputController.Resolve(key, false, shift).Kind);
    }

    [Fact]
    public void 不相关按键无动作()
    {
        Assert.Equal(
            PickerInputKind.None,
            PickerInputController.Resolve(Key.A, false, false).Kind);
    }
}

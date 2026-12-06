using ChromeSwitch.Core.Abstractions;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

public sealed class ProgramCaptureTests
{
    [Fact]
    public void 启动采集保留原始命令行参数副本和Shift快照()
    {
        var arguments = new List<string> { "https://example.com/a b" };
        var keyboard = new FakeKeyboardState { Shift = true };

        var captured = global::ChromeSwitch.Program.Capture(
            "\"C:\\Program Files\\Chrome Switch\\ChromeSwitch.exe\" \"https://example.com/a b\"",
            arguments,
            keyboard);
        arguments[0] = "changed";
        keyboard.Shift = false;

        Assert.Equal("\"C:\\Program Files\\Chrome Switch\\ChromeSwitch.exe\" \"https://example.com/a b\"", captured.RawCommandLine);
        Assert.Equal("https://example.com/a b", captured.Arguments.Single());
        Assert.True(captured.ShiftPressed);
        Assert.NotSame(arguments, captured.Arguments);
    }

    private sealed class FakeKeyboardState : IKeyboardState
    {
        public bool Shift { get; set; }

        public bool IsShiftPressed() => Shift;
    }
}

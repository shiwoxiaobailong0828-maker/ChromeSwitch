using ChromeSwitch.Core.Abstractions;

namespace ChromeSwitch;

internal sealed record CapturedStartupInput(
    string RawCommandLine,
    IReadOnlyList<string> Arguments,
    bool ShiftPressed);

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var rawCommandLine = Environment.CommandLine;
        var arguments = args;
        var shiftPressed = new SystemLayer.Input.WindowsKeyboardState().IsShiftPressed();
        var app = new App(rawCommandLine, arguments, shiftPressed);
        return app.Run();
    }

    internal static CapturedStartupInput Capture(
        string rawCommandLine,
        IReadOnlyList<string> arguments,
        IKeyboardState keyboardState)
    {
        ArgumentNullException.ThrowIfNull(rawCommandLine);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(keyboardState);
        return new CapturedStartupInput(
            rawCommandLine,
            arguments.ToArray(),
            keyboardState.IsShiftPressed());
    }
}

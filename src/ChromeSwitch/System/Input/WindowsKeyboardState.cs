using System.Runtime.InteropServices;
using ChromeSwitch.Core.Abstractions;

namespace ChromeSwitch.SystemLayer.Input;

public sealed class WindowsKeyboardState : IKeyboardState
{
    private const int LeftShift = 0xA0;
    private const int RightShift = 0xA1;
    private readonly Func<int, short> _getAsyncKeyState;

    public WindowsKeyboardState()
        : this(GetAsyncKeyState)
    {
    }

    internal WindowsKeyboardState(Func<int, short> getAsyncKeyState)
    {
        _getAsyncKeyState = getAsyncKeyState ??
            throw new ArgumentNullException(nameof(getAsyncKeyState));
    }

    public bool IsShiftPressed()
    {
        return IsPressed(_getAsyncKeyState(LeftShift)) ||
               IsPressed(_getAsyncKeyState(RightShift));
    }

    private static bool IsPressed(short state) => (state & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
}

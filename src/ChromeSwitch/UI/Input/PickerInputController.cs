using System.Windows.Input;

namespace ChromeSwitch.UI.Input;

internal enum PickerInputKind
{
    None,
    Number,
    MoveNext,
    MovePrevious,
    Accept,
    Cancel,
    ToggleRemember,
    OpenIncognito,
    CopyUrl,
    ToggleOther,
    OpenSearch,
    OpenBoth,
    Split,
}

internal sealed record PickerInputAction(
    PickerInputKind Kind,
    int Number = 0,
    bool Incognito = false);

internal static class PickerInputController
{
    internal static PickerInputAction ResolveForPicker(Key key, ModifierKeys modifiers, string? pairKeys)
    {
        var control = modifiers.HasFlag(ModifierKeys.Control);
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        if (pairKeys == null || key == Key.F && modifiers == ModifierKeys.Control)
            return Resolve(key, control, shift);
        var ch = key switch
        {
            >= Key.A and <= Key.Z => (char)('A' + (key - Key.A)),
            Key.D1 or Key.NumPad1 => '1',
            Key.D2 or Key.NumPad2 => '2',
            _ => '\0'
        };
        if (ch == '\0') return Resolve(key, control, shift);
        var index = pairKeys.IndexOf(ch);
        if (modifiers is not (ModifierKeys.None or ModifierKeys.Control) || control && index is not (0 or 1))
            return new(PickerInputKind.None);
        return index switch
        {
            0 or 1 => new(PickerInputKind.Number, index + 1, control),
            2 => new(PickerInputKind.OpenBoth),
            3 => new(PickerInputKind.Split),
            4 => new(PickerInputKind.CopyUrl),
            5 => new(PickerInputKind.OpenIncognito),
            6 => new(PickerInputKind.ToggleRemember),
            _ => new(PickerInputKind.None)
        };
    }

    internal static PickerInputAction Resolve(Key key, bool controlPressed, bool shiftPressed)
    {
        var number = NumberFromKey(key);
        if (number > 0)
        {
            return new PickerInputAction(PickerInputKind.Number, number, controlPressed);
        }

        if (controlPressed && key == Key.F)
        {
            return new PickerInputAction(PickerInputKind.OpenSearch);
        }

        if (!controlPressed && !shiftPressed)
        {
            switch (key)
            {
                case Key.R:
                    return new PickerInputAction(PickerInputKind.ToggleRemember);
                case Key.I:
                    return new PickerInputAction(PickerInputKind.OpenIncognito);
                case Key.C:
                    return new PickerInputAction(PickerInputKind.CopyUrl);
                case Key.Space:
                    return new PickerInputAction(PickerInputKind.ToggleOther);
                case Key.OemQuestion:
                case Key.Divide:
                    return new PickerInputAction(PickerInputKind.OpenSearch);
            }
        }

        return key switch
        {
            Key.Tab => new PickerInputAction(
                shiftPressed ? PickerInputKind.MovePrevious : PickerInputKind.MoveNext),
            Key.Right or Key.Down => new PickerInputAction(PickerInputKind.MoveNext),
            Key.Left or Key.Up => new PickerInputAction(PickerInputKind.MovePrevious),
            Key.Enter => new PickerInputAction(PickerInputKind.Accept),
            Key.Escape => new PickerInputAction(PickerInputKind.Cancel),
            _ => new PickerInputAction(PickerInputKind.None),
        };
    }

    private static int NumberFromKey(Key key)
    {
        if (key >= Key.D1 && key <= Key.D9)
        {
            return key - Key.D1 + 1;
        }

        if (key >= Key.NumPad1 && key <= Key.NumPad9)
        {
            return key - Key.NumPad1 + 1;
        }

        return 0;
    }
}

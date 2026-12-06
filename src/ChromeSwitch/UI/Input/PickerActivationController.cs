using ChromeSwitch.UI.ViewModels;

namespace ChromeSwitch.UI.Input;

internal sealed class PickerActivationController
{
    internal bool HasBeenActive { get; private set; }

    internal void Activated() => HasBeenActive = true;

    internal void Deactivated(PickerState state, Action cancel)
    {
        ArgumentNullException.ThrowIfNull(cancel);
        if (HasBeenActive && state == PickerState.Selecting)
        {
            cancel();
        }
    }
}

using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IWindowsSettingsOpener
{
    OperationResult<bool> OpenDefaultApps();
}

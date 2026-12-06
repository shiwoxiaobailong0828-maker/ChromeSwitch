using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IConfigRepository
{
    Task<ConfigReadResult> LoadAsync(CancellationToken cancellationToken);

    Task<OperationResult<AppConfig>> SaveChromePreferencesAsync(
        ChromeDisplayPreferences preferences,
        CancellationToken cancellationToken);

    Task<OperationResult<AppConfig>> SaveOtherBrowserPreferencesAsync(
        OtherBrowserDisplayPreferences preferences,
        CancellationToken cancellationToken);
}

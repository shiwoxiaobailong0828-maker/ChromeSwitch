using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

internal interface IScopedConfigRepository
{
    Task<OperationResult<AppConfig>> SaveChromePreferencesAsync(
        ChromeDisplayPreferences preferences,
        IReadOnlyCollection<string> discoveredIds,
        CancellationToken cancellationToken);

    Task<OperationResult<AppConfig>> SaveOtherBrowserPreferencesAsync(
        OtherBrowserDisplayPreferences preferences,
        IReadOnlyCollection<string> discoveredIds,
        CancellationToken cancellationToken);
}

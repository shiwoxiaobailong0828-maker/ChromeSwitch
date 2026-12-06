using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IChromeLocator
{
    Task<OperationResult<ChromeInstallation>> LocateAsync(
        CancellationToken cancellationToken);
}

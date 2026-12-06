using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IChromeProfileReader
{
    Task<CatalogReadResult<ChromeProfile>> ReadAsync(
        ChromeInstallation installation,
        CancellationToken cancellationToken);
}

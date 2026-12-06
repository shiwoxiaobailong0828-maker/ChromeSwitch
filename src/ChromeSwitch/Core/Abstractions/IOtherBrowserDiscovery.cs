using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IOtherBrowserDiscovery
{
    Task<CatalogReadResult<OtherBrowser>> DiscoverAsync(
        CancellationToken cancellationToken);
}

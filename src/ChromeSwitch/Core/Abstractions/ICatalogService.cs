using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

internal interface ICatalogService
{
    Task<CatalogServiceResult> LoadAsync(
        AppConfig config,
        CancellationToken cancellationToken);
}

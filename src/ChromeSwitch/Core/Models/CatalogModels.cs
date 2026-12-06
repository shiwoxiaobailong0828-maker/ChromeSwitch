using System.Collections.ObjectModel;

namespace ChromeSwitch.Core.Models;

public sealed record ChromeInstallation(string ExecutablePath);

public sealed record ChromeProfile(
    string ProfileId,
    string DisplayName,
    string? Subtitle,
    string? AvatarFilePath);

public sealed record OtherBrowser(
    string RegistrationId,
    string DisplayName,
    string ExecutablePath);

public sealed record CatalogSnapshot
{
    public CatalogSnapshot(
        IEnumerable<ChromeProfile> chromeProfiles,
        IEnumerable<OtherBrowser> otherBrowsers,
        IEnumerable<ChromeProfile> visibleChromeProfiles,
        IEnumerable<OtherBrowser> visibleOtherBrowsers,
        IEnumerable<OpenTarget> visibleTargets)
    {
        ChromeProfiles = ModelCollections.Freeze(chromeProfiles);
        OtherBrowsers = ModelCollections.Freeze(otherBrowsers);
        VisibleChromeProfiles = ModelCollections.Freeze(visibleChromeProfiles);
        VisibleOtherBrowsers = ModelCollections.Freeze(visibleOtherBrowsers);
        VisibleTargets = ModelCollections.Freeze(visibleTargets);
    }

    public static CatalogSnapshot Empty { get; } = new(
        [],
        [],
        [],
        [],
        []);

    public IReadOnlyList<ChromeProfile> ChromeProfiles { get; }

    public IReadOnlyList<OtherBrowser> OtherBrowsers { get; }

    public IReadOnlyList<ChromeProfile> VisibleChromeProfiles { get; }

    public IReadOnlyList<OtherBrowser> VisibleOtherBrowsers { get; }

    public IReadOnlyList<OpenTarget> VisibleTargets { get; }

    public bool HasVisibleTargets => VisibleTargets.Count > 0;
}

public sealed record CatalogServiceResult
{
    public CatalogServiceResult(
        CatalogSnapshot catalog,
        IEnumerable<UserError> warnings)
    {
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        Warnings = ModelCollections.Freeze(warnings);
    }

    public CatalogSnapshot Catalog { get; }

    public IReadOnlyList<UserError> Warnings { get; }
}

internal static class ModelCollections
{
    public static IReadOnlyList<T> Freeze<T>(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return new ReadOnlyCollection<T>(items.ToArray());
    }
}

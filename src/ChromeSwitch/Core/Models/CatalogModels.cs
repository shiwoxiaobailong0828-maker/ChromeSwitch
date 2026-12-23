using System.Collections.ObjectModel;

namespace ChromeSwitch.Core.Models;

public sealed record ChromeInstallation(string ExecutablePath);

public sealed record ChromeProfile
{
    public ChromeProfile(
        string profileId,
        string displayName,
        string? subtitle,
        string? avatarFilePath)
        : this(profileId, displayName, subtitle, avatarFilePath, null)
    {
    }

    public ChromeProfile(
        string profileId,
        string displayName,
        string? subtitle,
        string? avatarFilePath,
        uint? highlightColorArgb)
    {
        ProfileId = profileId;
        DisplayName = displayName;
        Subtitle = subtitle;
        AvatarFilePath = avatarFilePath;
        HighlightColorArgb = highlightColorArgb;
    }

    public string ProfileId { get; }

    public string DisplayName { get; }

    public string? Subtitle { get; }

    public string? AvatarFilePath { get; }

    public uint? HighlightColorArgb { get; }
}

public sealed record OtherBrowser
{
    public OtherBrowser(
        string registrationId,
        string displayName,
        string executablePath)
        : this(registrationId, displayName, executablePath, null, null, null, null)
    {
    }

    public OtherBrowser(
        string registrationId,
        string displayName,
        string executablePath,
        string? profileDirectory,
        string? subtitle,
        string? avatarFilePath,
        uint? highlightColorArgb)
    {
        RegistrationId = registrationId;
        DisplayName = displayName;
        ExecutablePath = executablePath;
        ProfileDirectory = profileDirectory;
        Subtitle = subtitle;
        AvatarFilePath = avatarFilePath;
        HighlightColorArgb = highlightColorArgb;
    }

    public string RegistrationId { get; }

    public string DisplayName { get; }

    public string ExecutablePath { get; }

    public string? ProfileDirectory { get; }

    public string? Subtitle { get; }

    public string? AvatarFilePath { get; }

    public uint? HighlightColorArgb { get; }
}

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

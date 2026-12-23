using System.IO;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Chrome;
using ChromeSwitch.SystemLayer.Files;

namespace ChromeSwitch.SystemLayer.Browsers;

/// <summary>
/// Wraps registry browser discovery and expands multi-profile entries for Microsoft Edge,
/// Google Chrome Beta, and Google Chrome Canary by reusing LocalStateProfileReader.
/// </summary>
internal sealed class MultiChannelBrowserDiscovery : IOtherBrowserDiscovery
{
    private readonly IOtherBrowserDiscovery _inner;
    private readonly ILocalFileSystem _fileSystem;
    private readonly string _localAppData;

    internal MultiChannelBrowserDiscovery(IOtherBrowserDiscovery inner)
        : this(inner, new PhysicalLocalFileSystem(), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
    {
    }

    internal MultiChannelBrowserDiscovery(
        IOtherBrowserDiscovery inner,
        ILocalFileSystem fileSystem,
        string localAppData)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _localAppData = localAppData ?? string.Empty;
    }

    public async Task<CatalogReadResult<OtherBrowser>> DiscoverAsync(CancellationToken cancellationToken)
    {
        var baseResult = await _inner.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        if (baseResult.FatalError is not null && baseResult.Items.Count == 0)
        {
            return baseResult;
        }

        var items = new List<OtherBrowser>();
        var warnings = new List<UserError>(baseResult.Warnings);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var browser in baseResult.Items)
        {
            var expanded = await TryExpandProfilesAsync(browser, cancellationToken).ConfigureAwait(false);
            if (expanded is { Count: > 0 })
            {
                foreach (var entry in expanded)
                {
                    if (seenIds.Add(entry.RegistrationId))
                    {
                        items.Add(entry);
                    }
                }
            }
            else if (seenIds.Add(browser.RegistrationId))
            {
                items.Add(browser);
            }
        }

        // Also probe Chrome Beta / Canary if not registered under StartMenuInternet.
        if (!string.IsNullOrWhiteSpace(_localAppData))
        {
            var extraChannels = new[]
            {
                (ChannelId: "ChromeBeta", Label: "Chrome Beta", ExeSuffix: Path.Combine("Google", "Chrome Beta", "Application", "chrome.exe"), UserData: Path.Combine(_localAppData, "Google", "Chrome Beta", "User Data")),
                (ChannelId: "ChromeCanary", Label: "Chrome Canary", ExeSuffix: Path.Combine("Google", "Chrome SxS", "Application", "chrome.exe"), UserData: Path.Combine(_localAppData, "Google", "Chrome SxS", "User Data")),
            };

            foreach (var channel in extraChannels)
            {
                var exe = LocateChannelExecutable(channel.ExeSuffix);
                if (exe is null)
                {
                    continue;
                }

                if (items.Any(existing => string.Equals(Path.GetFullPath(existing.ExecutablePath), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var reader = new LocalStateProfileReader(channel.UserData, _fileSystem);
                var profiles = await reader.ReadAsync(new ChromeInstallation(exe), cancellationToken).ConfigureAwait(false);
                if (profiles.FatalError is null && profiles.Items.Count > 0)
                {
                    foreach (var profile in profiles.Items)
                    {
                        var id = $"{channel.ChannelId}__{profile.ProfileId}";
                        if (TargetIdValidator.IsValid(id) && seenIds.Add(id))
                        {
                            items.Add(new OtherBrowser(
                                id,
                                $"{channel.Label} · {profile.DisplayName}",
                                exe,
                                profile.ProfileId,
                                profile.Subtitle,
                                profile.AvatarFilePath,
                                profile.HighlightColorArgb));
                        }
                    }
                }
            }
        }

        return CatalogReadResult<OtherBrowser>.Success(items, warnings);
    }

    private async Task<List<OtherBrowser>?> TryExpandProfilesAsync(
        OtherBrowser browser,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_localAppData))
        {
            return null;
        }

        var fileName = Path.GetFileName(browser.ExecutablePath);
        string? userDataPath = null;
        string? shortLabel = null;
        if (string.Equals(fileName, "msedge.exe", StringComparison.OrdinalIgnoreCase))
        {
            userDataPath = Path.Combine(_localAppData, "Microsoft", "Edge", "User Data");
            shortLabel = "Edge";
        }
        else
        {
            return null;
        }

        var reader = new LocalStateProfileReader(userDataPath, _fileSystem);
        var result = await reader.ReadAsync(new ChromeInstallation(browser.ExecutablePath), cancellationToken)
            .ConfigureAwait(false);
        if (result.FatalError is not null || result.Items.Count <= 1)
        {
            return null;
        }

        var expanded = new List<OtherBrowser>();
        foreach (var profile in result.Items)
        {
            var id = $"{browser.RegistrationId}__{profile.ProfileId}";
            if (!TargetIdValidator.IsValid(id))
            {
                continue;
            }

            expanded.Add(new OtherBrowser(
                id,
                $"{shortLabel} · {profile.DisplayName}",
                browser.ExecutablePath,
                profile.ProfileId,
                profile.Subtitle,
                profile.AvatarFilePath,
                profile.HighlightColorArgb));
        }

        return expanded.Count > 1 ? expanded : null;
    }

    private string? LocateChannelExecutable(string relativeSuffix)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            _localAppData,
        };
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var candidate = Path.Combine(root, relativeSuffix);
            if (_fileSystem.FileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

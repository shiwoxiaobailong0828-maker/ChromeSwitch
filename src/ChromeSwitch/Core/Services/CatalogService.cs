using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

internal sealed class CatalogService : ICatalogService
{
    private readonly IChromeLocator _chromeLocator;
    private readonly IChromeProfileReader _profileReader;
    private readonly IOtherBrowserDiscovery _otherBrowserDiscovery;

    internal CatalogService(
        IChromeLocator chromeLocator,
        IChromeProfileReader profileReader,
        IOtherBrowserDiscovery otherBrowserDiscovery)
    {
        _chromeLocator = chromeLocator ?? throw new ArgumentNullException(nameof(chromeLocator));
        _profileReader = profileReader ?? throw new ArgumentNullException(nameof(profileReader));
        _otherBrowserDiscovery = otherBrowserDiscovery ??
            throw new ArgumentNullException(nameof(otherBrowserDiscovery));
    }

    public async Task<CatalogServiceResult> LoadAsync(
        AppConfig config,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var chromeTask = ReadChrome(cancellationToken);
        var otherTask = _otherBrowserDiscovery.DiscoverAsync(cancellationToken);
        await Task.WhenAll(chromeTask, otherTask).ConfigureAwait(false);

        var chrome = chromeTask.Result;
        var other = otherTask.Result;
        var warnings = new List<UserError>();
        AddWarnings(warnings, chrome.Warnings, chrome.FatalError);
        AddWarnings(warnings, other.Warnings, other.FatalError);
        var catalog = Arrange(chrome.Items, other.Items, config);
        return new CatalogServiceResult(catalog, warnings);
    }

    public CatalogSnapshot Arrange(
        IReadOnlyList<ChromeProfile> chromeProfiles,
        IReadOnlyList<OtherBrowser> otherBrowsers,
        AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(chromeProfiles);
        ArgumentNullException.ThrowIfNull(otherBrowsers);
        ArgumentNullException.ThrowIfNull(config);
        var orderedChrome = OrderItems(
            chromeProfiles,
            config.ChromeProfiles.Order,
            profile => profile.ProfileId,
            profile => profile.DisplayName);
        var orderedOther = OrderItems(
            otherBrowsers,
            config.OtherBrowsers.Order,
            browser => browser.RegistrationId,
            browser => browser.DisplayName);
        var hiddenChrome = new HashSet<string>(
            config.ChromeProfiles.Hidden,
            StringComparer.OrdinalIgnoreCase);
        var hiddenOther = new HashSet<string>(
            config.OtherBrowsers.Hidden,
            StringComparer.OrdinalIgnoreCase);
        var visibleChrome = orderedChrome
            .Where(profile => !hiddenChrome.Contains(profile.ProfileId))
            .ToArray();
        var visibleOther = orderedOther
            .Where(browser => !hiddenOther.Contains(browser.RegistrationId))
            .ToArray();
        var visibleTargets = visibleChrome
            .Select(profile => new OpenTarget(OpenTargetKind.ChromeProfile, profile.ProfileId))
            .Concat(visibleOther.Select(browser =>
                new OpenTarget(OpenTargetKind.OtherBrowser, browser.RegistrationId)))
            .ToArray();
        return new CatalogSnapshot(
            orderedChrome,
            orderedOther,
            visibleChrome,
            visibleOther,
            visibleTargets);
    }

    private async Task<CatalogReadResult<ChromeProfile>> ReadChrome(
        CancellationToken cancellationToken)
    {
        var installation = await _chromeLocator.LocateAsync(cancellationToken)
            .ConfigureAwait(false);
        if (!installation.IsSuccess)
        {
            return CatalogReadResult<ChromeProfile>.Failure(installation.Error!);
        }

        return await _profileReader.ReadAsync(installation.Value!, cancellationToken)
            .ConfigureAwait(false);
    }

    private static IReadOnlyList<T> OrderItems<T>(
        IEnumerable<T> discoveredItems,
        IEnumerable<string> configuredOrder,
        Func<T, string> idSelector,
        Func<T, string> nameSelector)
    {
        var byId = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in discoveredItems)
        {
            byId.TryAdd(idSelector(item), item);
        }

        var ordered = new List<T>();
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var configuredId in configuredOrder)
        {
            if (byId.TryGetValue(configuredId, out var item) && added.Add(idSelector(item)))
            {
                ordered.Add(item);
            }
        }

        var newItems = byId.Values
            .Where(item => !added.Contains(idSelector(item)))
            .OrderBy(nameSelector, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(idSelector, StringComparer.OrdinalIgnoreCase);
        ordered.AddRange(newItems);
        return ordered.AsReadOnly();
    }

    private static void AddWarnings(
        List<UserError> destination,
        IEnumerable<UserError> warnings,
        UserError? fatalError)
    {
        destination.AddRange(warnings);
        if (fatalError is not null)
        {
            destination.Add(fatalError);
        }
    }
}

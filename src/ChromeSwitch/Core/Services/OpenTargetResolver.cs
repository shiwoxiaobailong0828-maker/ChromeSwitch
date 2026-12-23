using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public sealed class OpenTargetResolver : IOpenTargetResolver
{
    private readonly IChromeLocator _chromeLocator;
    private readonly IChromeProfileReader _profileReader;
    private readonly IOtherBrowserDiscovery _otherBrowserDiscovery;

    public OpenTargetResolver(
        IChromeLocator chromeLocator,
        IChromeProfileReader profileReader,
        IOtherBrowserDiscovery otherBrowserDiscovery)
    {
        _chromeLocator = chromeLocator ?? throw new ArgumentNullException(nameof(chromeLocator));
        _profileReader = profileReader ?? throw new ArgumentNullException(nameof(profileReader));
        _otherBrowserDiscovery = otherBrowserDiscovery ??
            throw new ArgumentNullException(nameof(otherBrowserDiscovery));
    }

    public async Task<OperationResult<ResolvedLaunchTarget>> ResolveAsync(
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(target.Kind) || !TargetIdValidator.IsValid(target.Id))
        {
            return StaleOrInvalid("TARGET_INVALID", "启动目标的类型或逻辑 ID 无效。");
        }

        return target.Kind switch
        {
            OpenTargetKind.ChromeProfile => await ResolveChrome(target, cancellationToken)
                .ConfigureAwait(false),
            OpenTargetKind.OtherBrowser => await ResolveOtherBrowser(target, cancellationToken)
                .ConfigureAwait(false),
            _ => StaleOrInvalid("TARGET_INVALID", "启动目标类型不受支持。"),
        };
    }

    private async Task<OperationResult<ResolvedLaunchTarget>> ResolveChrome(
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        var installation = await _chromeLocator.LocateAsync(cancellationToken)
            .ConfigureAwait(false);
        if (!installation.IsSuccess)
        {
            return OperationResult<ResolvedLaunchTarget>.Failure(installation.Error!);
        }

        var profiles = await _profileReader.ReadAsync(installation.Value!, cancellationToken)
            .ConfigureAwait(false);
        if (profiles.FatalError is not null)
        {
            return OperationResult<ResolvedLaunchTarget>.Failure(profiles.FatalError);
        }

        var profile = profiles.Items.FirstOrDefault(item =>
            string.Equals(item.ProfileId, target.Id, StringComparison.OrdinalIgnoreCase));
        return profile is null
            ? StaleOrInvalid("TARGET_STALE", "规则或选择指向的 Chrome 账号已不存在。")
            : OperationResult<ResolvedLaunchTarget>.Success(new ResolvedLaunchTarget(
                target,
                installation.Value!.ExecutablePath));
    }

    private async Task<OperationResult<ResolvedLaunchTarget>> ResolveOtherBrowser(
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        var browsers = await _otherBrowserDiscovery.DiscoverAsync(cancellationToken)
            .ConfigureAwait(false);
        if (browsers.FatalError is not null)
        {
            return OperationResult<ResolvedLaunchTarget>.Failure(browsers.FatalError);
        }

        var browser = browsers.Items.FirstOrDefault(item =>
            string.Equals(item.RegistrationId, target.Id, StringComparison.OrdinalIgnoreCase));
        return browser is null || string.IsNullOrEmpty(browser.ExecutablePath)
            ? StaleOrInvalid("TARGET_STALE", "规则或选择指向的其他浏览器已不存在。")
            : OperationResult<ResolvedLaunchTarget>.Success(new ResolvedLaunchTarget(
                target,
                browser.ExecutablePath,
                browser.ProfileDirectory));
    }

    private static OperationResult<ResolvedLaunchTarget> StaleOrInvalid(
        string code,
        string message)
    {
        return OperationResult<ResolvedLaunchTarget>.Failure(new UserError(code, message));
    }
}

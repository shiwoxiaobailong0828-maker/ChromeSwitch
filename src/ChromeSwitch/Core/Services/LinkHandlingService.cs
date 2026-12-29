using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public sealed class LinkHandlingService : ILinkHandlingService
{
    private readonly IRuleRepository _ruleRepository;
    private readonly IOpenTargetResolver _targetResolver;
    private readonly IBrowserLauncher _browserLauncher;

    internal Func<LaunchRequest, Task<OperationResult<ProcessLaunchResult>>>? InteractiveLaunch { get; init; }

    public LinkHandlingService(
        IRuleRepository ruleRepository,
        IOpenTargetResolver targetResolver,
        IBrowserLauncher browserLauncher)
    {
        _ruleRepository = ruleRepository ?? throw new ArgumentNullException(nameof(ruleRepository));
        _targetResolver = targetResolver ?? throw new ArgumentNullException(nameof(targetResolver));
        _browserLauncher = browserLauncher ?? throw new ArgumentNullException(nameof(browserLauncher));
    }

    public async Task<OperationResult<LinkCompletion>> CompleteSelectionAsync(
        PickerSession session,
        OpenTarget target,
        bool rememberHost,
        LaunchMode mode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(mode) ||
            (mode == LaunchMode.Incognito && target.Kind == OpenTargetKind.OtherBrowser))
        {
            return Failure(new UserError(
                "LAUNCH_MODE",
                "无痕模式仅支持 Chrome 账号，本次未启动浏览器。"));
        }

        var ruleSaved = false;
        if (mode == LaunchMode.Normal && rememberHost)
        {
            var save = await _ruleRepository.UpsertAsync(
                session.Url.NormalizedHost,
                target,
                cancellationToken).ConfigureAwait(false);
            if (!save.IsSuccess)
            {
                return Failure(save.Error!);
            }

            ruleSaved = true;
        }

        var resolved = await _targetResolver.ResolveAsync(target, cancellationToken)
            .ConfigureAwait(false);
        if (!resolved.IsSuccess)
        {
            return Failure(ruleSaved
                ? SavedButFailed(
                    resolved.Error!,
                    $"{resolved.Error!.Code}_RULE_SAVED",
                    "规则已保存，但启动目标解析失败。")
                : resolved.Error!);
        }

        if (mode == LaunchMode.Private &&
            target.Kind == OpenTargetKind.OtherBrowser &&
            !BrowserIncognitoSupport.SupportsPrivateWindow(resolved.Value!.ExecutablePath))
        {
            return Failure(new UserError(
                "LAUNCH_MODE",
                "当前浏览器不支持无痕/隐私启动参数，本次未启动浏览器。"));
        }

        var launchUrl = UrlSanitizer.ApplyIfNeeded(session.Url, session.StripTrackingParameters);
        var request = new LaunchRequest(resolved.Value!, launchUrl, mode);
        var launched = InteractiveLaunch == null ? _browserLauncher.Launch(request) :
            await InteractiveLaunch(request).ConfigureAwait(false);
        if (!launched.IsSuccess)
        {
            return Failure(ruleSaved
                ? SavedButFailed(
                    launched.Error!,
                    "LAUNCH_FAILED_RULE_SAVED",
                    "规则已保存，但浏览器启动失败。")
                : launched.Error!);
        }

        return OperationResult<LinkCompletion>.Success(new LinkCompletion(
            session.Origin,
            ruleSaved,
            launched.Value!));
    }

    private static UserError SavedButFailed(
        UserError original,
        string code,
        string prefix)
    {
        return new UserError(code, $"{prefix}{original.UserMessage}");
    }

    private static OperationResult<LinkCompletion> Failure(UserError error)
    {
        return OperationResult<LinkCompletion>.Failure(error);
    }
}

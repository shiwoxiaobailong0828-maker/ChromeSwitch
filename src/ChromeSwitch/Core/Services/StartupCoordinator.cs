using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

internal sealed class StartupCoordinator : IStartupCoordinator
{
    private readonly IUrlValidator _urlValidator;
    private readonly IConfigRepository _configRepository;
    private readonly IRuleRepository _ruleRepository;
    private readonly IRuleMatcher _ruleMatcher;
    private readonly IOpenTargetResolver _targetResolver;
    private readonly ICatalogService _catalogService;
    private readonly IParentProcessInspector? _parentProcessInspector;

    internal StartupCoordinator(
        IUrlValidator urlValidator,
        IConfigRepository configRepository,
        IRuleRepository ruleRepository,
        IRuleMatcher ruleMatcher,
        IOpenTargetResolver targetResolver,
        ICatalogService catalogService,
        IParentProcessInspector? parentProcessInspector = null)
    {
        _urlValidator = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));
        _configRepository = configRepository ?? throw new ArgumentNullException(nameof(configRepository));
        _ruleRepository = ruleRepository ?? throw new ArgumentNullException(nameof(ruleRepository));
        _ruleMatcher = ruleMatcher ?? throw new ArgumentNullException(nameof(ruleMatcher));
        _targetResolver = targetResolver ?? throw new ArgumentNullException(nameof(targetResolver));
        _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
        _parentProcessInspector = parentProcessInspector;
    }

    public Task<StartupPlan> CreatePlanAsync(
        StartupInput input,
        bool shiftPressed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Kind switch
        {
            StartupInputKind.Management => Task.FromResult(StartupPlan.Management()),
            StartupInputKind.Invalid => Task.FromResult(StartupPlan.Rejected(input.Error!)),
            StartupInputKind.Url => CreateUrlPlanAsync(
                input,
                shiftPressed,
                cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(input)),
        };
    }

    private async Task<StartupPlan> CreateUrlPlanAsync(
        StartupInput input,
        bool shiftPressed,
        CancellationToken cancellationToken)
    {
        var validated = _urlValidator.Validate(input.RawUrl);
        if (!validated.IsSuccess)
        {
            return StartupPlan.Rejected(validated.Error!);
        }

        var url = validated.Value!;
        var isPreview = input.Source == StartupSource.ManagementPreview;
        var forcedByProtocol = input.Source == StartupSource.CompanionProtocol;
        var explicitPicker = isPreview || forcedByProtocol || input.Source == StartupSource.Clipboard;
        var configTask = _configRepository.LoadAsync(cancellationToken);
        var rulesTask = _ruleRepository.LoadAsync(cancellationToken);
        await Task.WhenAll(configTask, rulesTask).ConfigureAwait(false);
        var configResult = configTask.Result;
        var rulesResult = rulesTask.Result;
        var warnings = new List<UserError>();
        if (configResult.FatalError is not null)
        {
            warnings.Add(configResult.FatalError);
        }

        warnings.AddRange(configResult.Warnings);
        if (rulesResult.FatalError is not null)
        {
            warnings.Add(rulesResult.FatalError);
        }

        warnings.AddRange(rulesResult.Issues.Select(issue =>
            new UserError(issue.Code, issue.UserMessage)));
        var config = configResult.FatalError is null
            ? configResult.Config
            : AppConfig.Empty;
        var canRemember = configResult.FatalError is null && rulesResult.FatalError is null;
        var stripTracking = config.StripTrackingParameters;

        string? sourceAppName = null;
        SourceAppRule? matchedSourceRule = null;
        if (!explicitPicker && config.SourceAppRules.Count > 0 && _parentProcessInspector is not null)
        {
            sourceAppName = _parentProcessInspector.TryGetParentProcessName();
            if (!string.IsNullOrWhiteSpace(sourceAppName))
            {
                matchedSourceRule = config.SourceAppRules.FirstOrDefault(rule =>
                    string.Equals(rule.ProcessName, sourceAppName, StringComparison.OrdinalIgnoreCase));
            }
        }

        var session = PickerSession.Create(
            url,
            isPreview ? PickerOrigin.ManagementPreview : PickerOrigin.ExternalUrl,
            shiftPressed,
            forcedByProtocol,
            sourceAppName,
            matchedSourceRule?.Target,
            stripTracking);

        if (!explicitPicker && !shiftPressed && canRemember)
        {
            var match = _ruleMatcher is RuleMatcher extendedMatcher
                ? extendedMatcher.Match(url, rulesResult.Rules)
                : _ruleMatcher.Match(url.NormalizedHost, rulesResult.Rules);
            if (!match.IsSuccess)
            {
                warnings.Add(match.Error!);
            }
            else if (match.Value is not null)
            {
                var resolved = await _targetResolver.ResolveAsync(
                    match.Value.Target,
                    cancellationToken).ConfigureAwait(false);
                if (resolved.IsSuccess)
                {
                    var launchUrl = UrlSanitizer.ApplyIfNeeded(url, stripTracking);
                    return StartupPlan.SilentLaunch(new LaunchRequest(
                        resolved.Value!,
                        launchUrl,
                        LaunchMode.Normal));
                }

                warnings.Add(new UserError(
                    "RULE_TARGET_STALE",
                    $"当前域名规则的目标已失效，请重新选择。{resolved.Error!.UserMessage}"));
            }
            else if (matchedSourceRule is { Action: SourceAppAction.Silent })
            {
                var resolved = await _targetResolver.ResolveAsync(
                    matchedSourceRule.Target,
                    cancellationToken).ConfigureAwait(false);
                if (resolved.IsSuccess)
                {
                    var launchUrl = UrlSanitizer.ApplyIfNeeded(url, stripTracking);
                    return StartupPlan.SilentLaunch(new LaunchRequest(
                        resolved.Value!,
                        launchUrl,
                        LaunchMode.Normal));
                }

                warnings.Add(new UserError(
                    "SOURCE_TARGET_STALE",
                    $"来源应用「{sourceAppName}」规则的目标已失效，请重新选择。{resolved.Error!.UserMessage}"));
            }
        }

        var catalog = await _catalogService.LoadAsync(config, cancellationToken)
            .ConfigureAwait(false);
        warnings.AddRange(catalog.Warnings);
        return StartupPlan.Picker(
            session,
            catalog.Catalog,
            warnings,
            canRemember,
            config.Theme,
            stripTracking);
    }
}

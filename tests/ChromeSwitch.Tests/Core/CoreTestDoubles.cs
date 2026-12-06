using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Tests.Core;

internal sealed class FakeChromeLocator : IChromeLocator
{
    public OperationResult<ChromeInstallation> Result { get; set; } =
        OperationResult<ChromeInstallation>.Success(
            new ChromeInstallation(@"C:\Chrome\chrome.exe"));

    public int Calls { get; private set; }

    public Task<OperationResult<ChromeInstallation>> LocateAsync(
        CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(Result);
    }
}

internal sealed class FakeChromeProfileReader : IChromeProfileReader
{
    public CatalogReadResult<ChromeProfile> Result { get; set; } =
        CatalogReadResult<ChromeProfile>.Success([]);

    public int Calls { get; private set; }

    public Task<CatalogReadResult<ChromeProfile>> ReadAsync(
        ChromeInstallation installation,
        CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(Result);
    }
}

internal sealed class FakeOtherBrowserDiscovery : IOtherBrowserDiscovery
{
    public CatalogReadResult<OtherBrowser> Result { get; set; } =
        CatalogReadResult<OtherBrowser>.Success([]);

    public int Calls { get; private set; }

    public Task<CatalogReadResult<OtherBrowser>> DiscoverAsync(
        CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(Result);
    }
}

internal sealed class FakeConfigRepository : IConfigRepository
{
    public ConfigReadResult LoadResult { get; set; } =
        ConfigReadResult.Success(AppConfig.Empty);

    public int LoadCalls { get; private set; }

    public Task<ConfigReadResult> LoadAsync(CancellationToken cancellationToken)
    {
        LoadCalls++;
        return Task.FromResult(LoadResult);
    }

    public Task<OperationResult<AppConfig>> SaveChromePreferencesAsync(
        ChromeDisplayPreferences preferences,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(OperationResult<AppConfig>.Success(LoadResult.Config));
    }

    public Task<OperationResult<AppConfig>> SaveOtherBrowserPreferencesAsync(
        OtherBrowserDisplayPreferences preferences,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(OperationResult<AppConfig>.Success(LoadResult.Config));
    }
}

internal sealed class FakeRuleRepository : IRuleRepository
{
    public RuleReadResult LoadResult { get; set; } = RuleReadResult.Success([]);

    public Func<string, OpenTarget, OperationResult<DomainRule>>? UpsertHandler { get; set; }

    public int LoadCalls { get; private set; }

    public List<(string Host, OpenTarget Target)> Upserts { get; } = [];

    public Task<RuleReadResult> LoadAsync(CancellationToken cancellationToken)
    {
        LoadCalls++;
        return Task.FromResult(LoadResult);
    }

    public Task<OperationResult<DomainRule>> UpsertAsync(
        string hostText,
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        Upserts.Add((hostText, target));
        var result = UpsertHandler?.Invoke(hostText, target) ??
            OperationResult<DomainRule>.Success(new DomainRule(hostText, target));
        return Task.FromResult(result);
    }

    public Task<OperationResult<string>> DeleteAsync(
        string hostText,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(OperationResult<string>.Success(hostText));
    }
}

internal sealed class FakeTargetResolver : IOpenTargetResolver
{
    public Func<OpenTarget, OperationResult<ResolvedLaunchTarget>> Handler { get; set; } =
        target => OperationResult<ResolvedLaunchTarget>.Success(
            new ResolvedLaunchTarget(
                target,
                target.Kind == OpenTargetKind.ChromeProfile
                    ? @"C:\Chrome\chrome.exe"
                    : @"C:\Browsers\other.exe"));

    public List<OpenTarget> Targets { get; } = [];

    public Task<OperationResult<ResolvedLaunchTarget>> ResolveAsync(
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        Targets.Add(target);
        return Task.FromResult(Handler(target));
    }
}

internal sealed class FakeBrowserLauncher : IBrowserLauncher
{
    public OperationResult<ProcessLaunchResult> Result { get; set; } =
        OperationResult<ProcessLaunchResult>.Success(new ProcessLaunchResult(123));

    public List<LaunchRequest> Requests { get; } = [];

    public OperationResult<ProcessLaunchResult> Launch(LaunchRequest request)
    {
        Requests.Add(request);
        return Result;
    }
}

internal sealed class FakeCatalogService : ICatalogService
{
    public CatalogServiceResult Result { get; set; } = new(
        CatalogSnapshot.Empty,
        []);

    public int LoadCalls { get; private set; }

    public AppConfig? LastConfig { get; private set; }

    public Task<CatalogServiceResult> LoadAsync(
        AppConfig config,
        CancellationToken cancellationToken)
    {
        LoadCalls++;
        LastConfig = config;
        return Task.FromResult(Result);
    }
}

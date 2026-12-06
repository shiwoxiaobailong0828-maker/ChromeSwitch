using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.UI.ViewModels;

namespace ChromeSwitch.Tests.Ui;

internal sealed class MainTestContext
{
    internal MainTestContext()
    {
        Config = new FakeMainConfigRepository();
        Rules = new FakeMainRuleRepository();
        Catalog = new FakeMainCatalogService();
        Registration = new FakeMainRegistrationService();
        Settings = new FakeMainSettingsOpener();
        Paths = new FakePortablePathProvider();
        Dialogs = new FakeUserDialogService();
        PickerDialogs = new FakePickerDialogService();
        Startup = new FakeStartupCoordinator();
        ViewModel = new MainViewModel(
            Config,
            Rules,
            Catalog,
            Registration,
            Settings,
            Paths,
            new UrlValidator(new HostNameNormalizer()),
            new HostNameNormalizer(),
            Startup,
            PickerDialogs,
            Dialogs);
    }

    internal MainViewModel ViewModel { get; }

    internal FakeMainConfigRepository Config { get; }

    internal FakeMainRuleRepository Rules { get; }

    internal FakeMainCatalogService Catalog { get; }

    internal FakeMainRegistrationService Registration { get; }

    internal FakeMainSettingsOpener Settings { get; }

    internal FakePortablePathProvider Paths { get; }

    internal FakeUserDialogService Dialogs { get; }

    internal FakePickerDialogService PickerDialogs { get; }

    internal FakeStartupCoordinator Startup { get; }
}

internal sealed class FakeMainConfigRepository : IConfigRepository, IScopedConfigRepository
{
    public ConfigReadResult LoadResult { get; set; } = ConfigReadResult.Success(AppConfig.Empty);

    public ChromeDisplayPreferences? SavedChrome { get; private set; }

    public OtherBrowserDisplayPreferences? SavedOther { get; private set; }

    public UserError? SaveError { get; set; }

    public int LoadCalls { get; private set; }

    public int SaveChromeCalls { get; private set; }

    public int SaveOtherCalls { get; private set; }

    public Func<ChromeDisplayPreferences, Task<OperationResult<AppConfig>>>? SaveChromeHandler { get; set; }

    public Func<OtherBrowserDisplayPreferences, Task<OperationResult<AppConfig>>>? SaveOtherHandler { get; set; }

    public Task<ConfigReadResult> LoadAsync(CancellationToken cancellationToken)
    {
        LoadCalls++;
        return Task.FromResult(LoadResult);
    }

    public Task<OperationResult<AppConfig>> SaveChromePreferencesAsync(
        ChromeDisplayPreferences preferences,
        CancellationToken cancellationToken)
    {
        SavedChrome = preferences;
        SaveChromeCalls++;
        if (SaveChromeHandler is not null)
        {
            return SaveChromeHandler(preferences);
        }

        if (SaveError is not null)
        {
            return Task.FromResult(OperationResult<AppConfig>.Failure(SaveError));
        }

        var current = LoadResult.Config;
        return Task.FromResult(OperationResult<AppConfig>.Success(
            new AppConfig(preferences, current.OtherBrowsers)));
    }

    public Task<OperationResult<AppConfig>> SaveOtherBrowserPreferencesAsync(
        OtherBrowserDisplayPreferences preferences,
        CancellationToken cancellationToken)
    {
        SavedOther = preferences;
        SaveOtherCalls++;
        if (SaveOtherHandler is not null)
        {
            return SaveOtherHandler(preferences);
        }

        if (SaveError is not null)
        {
            return Task.FromResult(OperationResult<AppConfig>.Failure(SaveError));
        }

        var current = LoadResult.Config;
        return Task.FromResult(OperationResult<AppConfig>.Success(
            new AppConfig(current.ChromeProfiles, preferences)));
    }
    public Task<OperationResult<AppConfig>> SaveChromePreferencesAsync(
        ChromeDisplayPreferences preferences,
        IReadOnlyCollection<string> discoveredIds,
        CancellationToken cancellationToken)
    {
        var latest = LoadResult.Config.ChromeProfiles;
        var discovered = discoveredIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var merged = new ChromeDisplayPreferences(
            preferences.Order.Where(discovered.Contains)
                .Concat(latest.Order.Where(id => !discovered.Contains(id)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            preferences.Hidden.Where(discovered.Contains)
                .Concat(latest.Hidden.Where(id => !discovered.Contains(id)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray());
        SavedChrome = merged;
        SaveChromeCalls++;
        if (SaveError is not null)
        {
            return Task.FromResult(OperationResult<AppConfig>.Failure(SaveError));
        }

        return SaveChromeHandler?.Invoke(merged) ?? Task.FromResult(
            OperationResult<AppConfig>.Success(new AppConfig(merged, LoadResult.Config.OtherBrowsers)));
    }

    public Task<OperationResult<AppConfig>> SaveOtherBrowserPreferencesAsync(
        OtherBrowserDisplayPreferences preferences,
        IReadOnlyCollection<string> discoveredIds,
        CancellationToken cancellationToken)
    {
        var latest = LoadResult.Config.OtherBrowsers;
        var discovered = discoveredIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var merged = new OtherBrowserDisplayPreferences(
            preferences.Order.Where(discovered.Contains)
                .Concat(latest.Order.Where(id => !discovered.Contains(id)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            preferences.Hidden.Where(discovered.Contains)
                .Concat(latest.Hidden.Where(id => !discovered.Contains(id)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray());
        SavedOther = merged;
        SaveOtherCalls++;
        if (SaveError is not null)
        {
            return Task.FromResult(OperationResult<AppConfig>.Failure(SaveError));
        }

        return SaveOtherHandler?.Invoke(merged) ?? Task.FromResult(
            OperationResult<AppConfig>.Success(new AppConfig(LoadResult.Config.ChromeProfiles, merged)));
    }
}

internal sealed class FakeMainRuleRepository : IRuleRepository, IRuleRenameRepository
{
    private readonly List<DomainRule> _rules = [];

    public UserError? WriteError { get; set; }

    public int LoadCalls { get; private set; }

    public int UpsertCalls { get; private set; }

    public int DeleteCalls { get; private set; }

    public Task<RuleReadResult> LoadAsync(CancellationToken cancellationToken)
    {
        LoadCalls++;
        return Task.FromResult(RuleReadResult.Success(_rules.ToArray()));
    }

    public Task<OperationResult<DomainRule>> UpsertAsync(
        string hostText,
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        UpsertCalls++;
        if (WriteError is not null)
        {
            return Task.FromResult(OperationResult<DomainRule>.Failure(WriteError));
        }

        _rules.RemoveAll(rule => rule.Host == hostText);
        var rule = new DomainRule(hostText, target);
        _rules.Add(rule);
        return Task.FromResult(OperationResult<DomainRule>.Success(rule));
    }

    public Task<OperationResult<DomainRule>> RenameAsync(
        string originalHost,
        string newHost,
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        UpsertCalls++;
        if (WriteError is not null)
        {
            return Task.FromResult(OperationResult<DomainRule>.Failure(WriteError));
        }

        _rules.RemoveAll(rule => rule.Host == originalHost || rule.Host == newHost);
        var renamed = new DomainRule(newHost, target);
        _rules.Add(renamed);
        return Task.FromResult(OperationResult<DomainRule>.Success(renamed));
    }

    public Task<OperationResult<string>> DeleteAsync(
        string hostText,
        CancellationToken cancellationToken)
    {
        DeleteCalls++;
        if (WriteError is not null)
        {
            return Task.FromResult(OperationResult<string>.Failure(WriteError));
        }

        _rules.RemoveAll(rule => rule.Host == hostText);
        return Task.FromResult(OperationResult<string>.Success(hostText));
    }
}

internal sealed class FakeMainCatalogService : ICatalogService
{
    public int LoadCalls { get; private set; }

    public List<UserError> Warnings { get; } = [];

    public Task<CatalogServiceResult> LoadAsync(
        AppConfig config,
        CancellationToken cancellationToken)
    {
        LoadCalls++;
        var chrome = new[]
        {
            new ChromeProfile("Default", "大号", null, null),
            new ChromeProfile("Profile 1", "小号", null, null),
        };
        var other = new[]
        {
            new OtherBrowser("Firefox", "Firefox", @"C:\Firefox\firefox.exe"),
        };
        var visibleChrome = chrome.Where(profile =>
            !config.ChromeProfiles.Hidden.Contains(profile.ProfileId)).ToArray();
        var visibleOther = other.Where(browser =>
            !config.OtherBrowsers.Hidden.Contains(browser.RegistrationId)).ToArray();
        var targets = visibleChrome.Select(profile =>
                new OpenTarget(OpenTargetKind.ChromeProfile, profile.ProfileId))
            .Concat(visibleOther.Select(browser =>
                new OpenTarget(OpenTargetKind.OtherBrowser, browser.RegistrationId)))
            .ToArray();
        return Task.FromResult(new CatalogServiceResult(
            new CatalogSnapshot(chrome, other, visibleChrome, visibleOther, targets),
            Warnings));
    }
}

internal sealed class FakeMainRegistrationService : IRegistrationService
{
    public RegistrationStatus Status { get; set; } = new(
        RegistrationState.NotRegistered,
        "尚未注册");

    public UserError? RegisterError { get; set; }

    public UserError? CleanupError { get; set; }

    public int StatusCalls { get; private set; }

    public int RegisterCalls { get; private set; }

    public int CleanupCalls { get; private set; }

    public string? RegisteredPath { get; private set; }

    public RegistrationStatus GetStatus(string currentExecutablePath)
    {
        StatusCalls++;
        return Status;
    }

    public OperationResult<RegistrationSummary> Register(string currentExecutablePath)
    {
        RegisterCalls++;
        RegisteredPath = currentExecutablePath;
        if (RegisterError is not null)
        {
            return OperationResult<RegistrationSummary>.Failure(RegisterError);
        }

        Status = new RegistrationStatus(RegistrationState.RegisteredCurrent, "已注册");
        return OperationResult<RegistrationSummary>.Success(new RegistrationSummary(
            true,
            "浏览器候选已登记，请在 Windows 默认应用设置中选择 ChromeSwitch。"));
    }

    public OperationResult<RegistrationSummary> Cleanup()
    {
        CleanupCalls++;
        if (CleanupError is not null)
        {
            return OperationResult<RegistrationSummary>.Failure(CleanupError);
        }

        Status = new RegistrationStatus(RegistrationState.NotRegistered, "尚未注册");
        return OperationResult<RegistrationSummary>.Success(new RegistrationSummary(
            true,
            "请在 Windows 默认应用里重新选择 Chrome 或其他浏览器。"));
    }
}

internal sealed class FakeMainSettingsOpener : IWindowsSettingsOpener
{
    public int Calls { get; private set; }

    public UserError? Error { get; set; }

    public OperationResult<bool> OpenDefaultApps()
    {
        Calls++;
        return Error is null
            ? OperationResult<bool>.Success(true)
            : OperationResult<bool>.Failure(Error);
    }
}

internal sealed class FakePortablePathProvider : IPortablePathProvider
{
    public string ExecutablePath { get; set; } = @"C:\Portable\ChromeSwitch.exe";

    public string ConfigPath => @"C:\Portable\config.json";

    public string RulesPath => @"C:\Portable\rules.json";
}

internal sealed class FakeStartupCoordinator : IStartupCoordinator
{
    public List<(StartupInput Input, bool Shift)> Calls { get; } = [];

    public Task<StartupPlan> CreatePlanAsync(
        StartupInput input,
        bool shiftPressed,
        CancellationToken cancellationToken)
    {
        Calls.Add((input, shiftPressed));
        var url = new UrlValidator(new HostNameNormalizer()).Validate(input.RawUrl);
        var profile = new ChromeProfile("Default", "大号", null, null);
        var target = new OpenTarget(OpenTargetKind.ChromeProfile, "Default");
        var catalog = new CatalogSnapshot([profile], [], [profile], [], [target]);
        var session = PickerSession.Create(url.Value!, PickerOrigin.ManagementPreview, shiftPressed);
        return Task.FromResult(StartupPlan.Picker(session, catalog, [], true));
    }
}

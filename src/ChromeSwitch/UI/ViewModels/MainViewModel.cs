using System.Collections.ObjectModel;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.Services;

namespace ChromeSwitch.UI.ViewModels;

internal sealed class MainViewModel : ViewModelBase
{
    private readonly IConfigRepository _configRepository;
    private readonly IRuleRepository _ruleRepository;
    private readonly ICatalogService _catalogService;
    private readonly IRegistrationService _registrationService;
    private readonly IWindowsSettingsOpener _settingsOpener;
    private readonly IPortablePathProvider _pathProvider;
    private readonly IUrlValidator _urlValidator;
    private readonly IHostNameNormalizer _hostNameNormalizer;
    private readonly IStartupCoordinator _startupCoordinator;
    private readonly IPickerDialogService _pickerDialogService;
    private readonly IUserDialogService _dialogService;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private AppConfig _currentConfig = AppConfig.Empty;
    private string _statusMessage = "正在加载本地设置。";
    private string _registrationText = string.Empty;
    private string _testUrl = "https://example.com/";
    private string _previewError = string.Empty;
    private string _chromeDirtyText = string.Empty;
    private string _otherDirtyText = string.Empty;
    private bool _chromeDirty;
    private bool _otherDirty;
    private bool _canSaveConfig;
    private bool _canEditRules;
    private bool _pathChanged;
    private bool _isBusy;
    private bool _previewOpen;
    private int _chromeEditVersion;
    private int _otherEditVersion;
    private bool _chromeSaving;
    private bool _otherSaving;
    private RuleItemViewModel? _selectedRule;
    private RuleItemViewModel? _editorRule;

    internal MainViewModel(
        IConfigRepository configRepository,
        IRuleRepository ruleRepository,
        ICatalogService catalogService,
        IRegistrationService registrationService,
        IWindowsSettingsOpener settingsOpener,
        IPortablePathProvider pathProvider,
        IUrlValidator urlValidator,
        IHostNameNormalizer hostNameNormalizer,
        IStartupCoordinator startupCoordinator,
        IPickerDialogService pickerDialogService,
        IUserDialogService dialogService)
    {
        _configRepository = configRepository ?? throw new ArgumentNullException(nameof(configRepository));
        _ruleRepository = ruleRepository ?? throw new ArgumentNullException(nameof(ruleRepository));
        _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
        _registrationService = registrationService ?? throw new ArgumentNullException(nameof(registrationService));
        _settingsOpener = settingsOpener ?? throw new ArgumentNullException(nameof(settingsOpener));
        _pathProvider = pathProvider ?? throw new ArgumentNullException(nameof(pathProvider));
        _urlValidator = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));
        _hostNameNormalizer = hostNameNormalizer ?? throw new ArgumentNullException(nameof(hostNameNormalizer));
        _startupCoordinator = startupCoordinator ?? throw new ArgumentNullException(nameof(startupCoordinator));
        _pickerDialogService = pickerDialogService ?? throw new ArgumentNullException(nameof(pickerDialogService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
    }

    public ObservableCollection<CatalogItemViewModel> ChromeItems { get; } = [];

    public ObservableCollection<CatalogItemViewModel> OtherItems { get; } = [];

    public ObservableCollection<RuleItemViewModel> Rules { get; } = [];

    public ObservableCollection<string> LoadIssues { get; } = [];

    public ObservableCollection<RuleTargetOption> TargetOptions { get; } = [];

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string RegistrationText
    {
        get => _registrationText;
        private set => SetProperty(ref _registrationText, value);
    }

    public string TestUrl
    {
        get => _testUrl;
        set => SetProperty(ref _testUrl, value);
    }

    public string PreviewError
    {
        get => _previewError;
        private set => SetProperty(ref _previewError, value);
    }

    public string ChromeDirtyText
    {
        get => _chromeDirtyText;
        private set => SetProperty(ref _chromeDirtyText, value);
    }

    public string OtherDirtyText
    {
        get => _otherDirtyText;
        private set => SetProperty(ref _otherDirtyText, value);
    }

    public bool ChromeDirty
    {
        get => _chromeDirty;
        private set => SetProperty(ref _chromeDirty, value);
    }

    public bool OtherDirty
    {
        get => _otherDirty;
        private set => SetProperty(ref _otherDirty, value);
    }

    public bool CanSaveConfig
    {
        get => _canSaveConfig;
        private set
        {
            if (SetProperty(ref _canSaveConfig, value))
            {
                Notify(nameof(CanSaveChrome));
                Notify(nameof(CanSaveOther));
            }
        }
    }

    public bool CanSaveChrome => CanSaveConfig && !CatalogUnavailableChrome;

    public bool CanSaveOther => CanSaveConfig && !CatalogUnavailableOther;

    private bool CatalogUnavailableChrome { get; set; }

    private bool CatalogUnavailableOther { get; set; }

    public bool CanEditRules
    {
        get => _canEditRules;
        private set => SetProperty(ref _canEditRules, value);
    }

    public bool PathChanged
    {
        get => _pathChanged;
        private set => SetProperty(ref _pathChanged, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public RuleItemViewModel? SelectedRule
    {
        get => _selectedRule;
        set
        {
            SetProperty(ref _selectedRule, value);
            EditorRule = value?.CreateEditor();
        }
    }

    public RuleItemViewModel? EditorRule
    {
        get => _editorRule;
        private set => SetProperty(ref _editorRule, value);
    }

    internal async Task InitializeAsync() => await RefreshAsync().ConfigureAwait(true);

    internal async Task RefreshAsync()
    {
        await _refreshLock.WaitAsync().ConfigureAwait(true);
        try
        {
            IsBusy = true;
            var configTask = _configRepository.LoadAsync(CancellationToken.None);
            var rulesTask = _ruleRepository.LoadAsync(CancellationToken.None);
            await Task.WhenAll(configTask, rulesTask).ConfigureAwait(true);
            var configResult = configTask.Result;
            var rulesResult = rulesTask.Result;
            _currentConfig = configResult.Config;
            CanSaveConfig = configResult.FatalError is null;
            CanEditRules = rulesResult.FatalError is null;
            var catalog = await _catalogService.LoadAsync(
                CanSaveConfig ? configResult.Config : AppConfig.Empty,
                CancellationToken.None).ConfigureAwait(true);
            CatalogUnavailableChrome = catalog.Warnings.Any(warning =>
                warning.Code == "CHROME_NOT_FOUND" ||
                warning.Code == "CHROME_DISCOVERY_FAILED" ||
                warning.Code.StartsWith("LOCAL_STATE_", StringComparison.Ordinal));
            CatalogUnavailableOther = catalog.Warnings.Any(warning =>
                warning.Code == "BROWSER_DISCOVERY_FAILED");
            Notify(nameof(CanSaveChrome));
            Notify(nameof(CanSaveOther));
            PopulateCatalog(catalog.Catalog);
            PopulateRules(rulesResult);
            PopulateIssues(configResult, rulesResult, catalog.Warnings);
            RefreshRegistrationStatus();
            StatusMessage = LoadIssues.Count > 0
                ? "部分内容存在问题，请查看页面提示。"
                : "本地配置、规则和浏览器目录已加载。";
        }
        finally
        {
            IsBusy = false;
            _refreshLock.Release();
        }
    }

    internal void MoveChrome(CatalogItemViewModel item, int delta)
    {
        if (Move(ChromeItems, item, delta))
        {
            MarkChromeDirty();
        }
    }

    internal void MoveOther(CatalogItemViewModel item, int delta)
    {
        if (Move(OtherItems, item, delta))
        {
            MarkOtherDirty();
        }
    }

    internal void SetChromeHidden(CatalogItemViewModel item, bool hidden)
    {
        if (item.IsHidden == hidden)
        {
            return;
        }

        item.IsHidden = hidden;
        MarkChromeDirty();
    }

    internal void SetOtherHidden(CatalogItemViewModel item, bool hidden)
    {
        if (item.IsHidden == hidden)
        {
            return;
        }

        item.IsHidden = hidden;
        MarkOtherDirty();
    }

    internal void MarkChromeDirty()
    {
        _chromeEditVersion++;
        ChromeDirty = true;
        ChromeDirtyText = "Chrome 账号顺序或隐藏状态尚未保存。";
    }

    internal void MarkOtherDirty()
    {
        _otherEditVersion++;
        OtherDirty = true;
        OtherDirtyText = "其他浏览器顺序或隐藏状态尚未保存。";
    }

    internal async Task SaveChromeAsync()
    {
        if (!CanSaveChrome)
        {
            ReportSaveFailure("当前配置或 Chrome 目录不可安全读取，不能保存 Chrome 设置。");
            return;
        }

        if (_chromeSaving)
        {
            return;
        }

        _chromeSaving = true;
        var submittedVersion = _chromeEditVersion;
        var preferences = BuildChromePreferences();
        try
        {
            var result = _configRepository is IScopedConfigRepository scoped
                ? await scoped.SaveChromePreferencesAsync(
                    preferences,
                    ChromeItems.Select(item => item.Id).ToArray(),
                    CancellationToken.None).ConfigureAwait(true)
                : await _configRepository.SaveChromePreferencesAsync(
                    preferences,
                    CancellationToken.None).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                _currentConfig = new AppConfig(result.Value!.ChromeProfiles, _currentConfig.OtherBrowsers);
                if (submittedVersion == _chromeEditVersion)
                {
                    ChromeDirty = false;
                    ChromeDirtyText = "Chrome 账号设置已保存。";
                }
                else
                {
                    ChromeDirty = true;
                    ChromeDirtyText = "保存期间又有新的 Chrome 修改，最新修改尚未保存。";
                }

                return;
            }

            ChromeDirty = true;
            ChromeDirtyText = "Chrome 账号顺序或隐藏状态尚未保存。";
            ReportSaveFailure(result.Error!.UserMessage);
        }
        finally
        {
            _chromeSaving = false;
        }
    }

    internal async Task SaveOtherAsync()
    {
        if (!CanSaveOther)
        {
            ReportSaveFailure("当前配置或其他浏览器目录不可安全读取，不能保存这些设置。");
            return;
        }

        if (_otherSaving)
        {
            return;
        }

        _otherSaving = true;
        var submittedVersion = _otherEditVersion;
        var preferences = BuildOtherPreferences();
        try
        {
            var result = _configRepository is IScopedConfigRepository scoped
                ? await scoped.SaveOtherBrowserPreferencesAsync(
                    preferences,
                    OtherItems.Select(item => item.Id).ToArray(),
                    CancellationToken.None).ConfigureAwait(true)
                : await _configRepository.SaveOtherBrowserPreferencesAsync(
                    preferences,
                    CancellationToken.None).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                _currentConfig = new AppConfig(_currentConfig.ChromeProfiles, result.Value!.OtherBrowsers);
                if (submittedVersion == _otherEditVersion)
                {
                    OtherDirty = false;
                    OtherDirtyText = "其他浏览器设置已保存。";
                }
                else
                {
                    OtherDirty = true;
                    OtherDirtyText = "保存期间又有新的其他浏览器修改，最新修改尚未保存。";
                }

                return;
            }

            OtherDirty = true;
            OtherDirtyText = "其他浏览器顺序或隐藏状态尚未保存。";
            ReportSaveFailure(result.Error!.UserMessage);
        }
        finally
        {
            _otherSaving = false;
        }
    }

    private ChromeDisplayPreferences BuildChromePreferences()
    {
        var discovered = ChromeItems.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var order = ChromeItems.Select(item => item.Id)
            .Concat(_currentConfig.ChromeProfiles.Order.Where(id => !discovered.Contains(id)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var hidden = ChromeItems.Where(item => item.IsHidden).Select(item => item.Id)
            .Concat(_currentConfig.ChromeProfiles.Hidden.Where(id => !discovered.Contains(id)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new ChromeDisplayPreferences(order, hidden);
    }

    private OtherBrowserDisplayPreferences BuildOtherPreferences()
    {
        var discovered = OtherItems.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var order = OtherItems.Select(item => item.Id)
            .Concat(_currentConfig.OtherBrowsers.Order.Where(id => !discovered.Contains(id)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var hidden = OtherItems.Where(item => item.IsHidden).Select(item => item.Id)
            .Concat(_currentConfig.OtherBrowsers.Hidden.Where(id => !discovered.Contains(id)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new OtherBrowserDisplayPreferences(order, hidden);
    }

    internal void NewRule()
    {
        if (!CanEditRules || TargetOptions.Count == 0)
        {
            EditorRule = null;
            return;
        }

        SelectedRule = null;
        var target = TargetOptions[0];
        EditorRule = new RuleItemViewModel(
            string.Empty,
            string.Empty,
            target.Target,
            target);
    }

    internal async Task SaveRuleAsync()
    {
        if (!CanEditRules || EditorRule is null || EditorRule.SelectedTarget is null)
        {
            return;
        }

        var host = _hostNameNormalizer.NormalizeRuleHost(EditorRule.EditHost);
        if (!host.IsSuccess)
        {
            StatusMessage = "规则未保存：" + host.Error!.UserMessage;
            _dialogService.Error(host.Error.UserMessage);
            return;
        }

        OperationResult<DomainRule> result;
        if (EditorRule.OriginalHost.Length > 0 &&
            EditorRule.OriginalHost != host.Value)
        {
            if (_ruleRepository is not IRuleRenameRepository renameRepository)
            {
                StatusMessage = "规则未保存：当前存储不支持原子修改主机名。";
                _dialogService.Error(StatusMessage);
                return;
            }

            result = await renameRepository.RenameAsync(
                EditorRule.OriginalHost,
                host.Value!,
                EditorRule.SelectedTarget.Target,
                CancellationToken.None).ConfigureAwait(true);
        }
        else
        {
            result = await _ruleRepository.UpsertAsync(
                host.Value!,
                EditorRule.SelectedTarget.Target,
                CancellationToken.None).ConfigureAwait(true);
        }
        if (!result.IsSuccess)
        {
            StatusMessage = "规则未保存：" + result.Error!.UserMessage;
            _dialogService.Error(result.Error.UserMessage);
            return;
        }

        StatusMessage = "规则已保存。";
        await RefreshAsync().ConfigureAwait(true);
        SelectedRule = Rules.FirstOrDefault(rule => rule.Host == host.Value);
    }

    internal async Task DeleteRuleAsync()
    {
        if (!CanEditRules || EditorRule is null || EditorRule.OriginalHost.Length == 0)
        {
            return;
        }

        if (!_dialogService.Confirm("确定删除当前域名规则吗？此操作不会删除浏览器账号。"))
        {
            return;
        }

        var result = await _ruleRepository.DeleteAsync(
            EditorRule.OriginalHost,
            CancellationToken.None).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            StatusMessage = "规则未删除：" + result.Error!.UserMessage;
            _dialogService.Error(result.Error.UserMessage);
            return;
        }

        StatusMessage = "规则已删除。";
        EditorRule = null;
        await RefreshAsync().ConfigureAwait(true);
    }

    internal async Task PreviewAsync()
    {
        if (_previewOpen)
        {
            return;
        }

        var validated = _urlValidator.Validate(TestUrl);
        if (!validated.IsSuccess)
        {
            PreviewError = validated.Error!.UserMessage;
            return;
        }

        PreviewError = string.Empty;
        _previewOpen = true;
        try
        {
            var plan = await _startupCoordinator.CreatePlanAsync(
                StartupInput.Url(validated.Value!.OriginalText, StartupSource.ManagementPreview),
                shiftPressed: false,
                CancellationToken.None).ConfigureAwait(true);
            if (plan.Kind != StartupPlanKind.ShowPicker)
            {
                PreviewError = plan.Error?.UserMessage ?? "无法创建管理预览。";
                return;
            }

            await _pickerDialogService.ShowAsync(plan).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }
        finally
        {
            _previewOpen = false;
        }
    }

    internal void Register()
    {
        var result = _registrationService.Register(_pathProvider.ExecutablePath);
        if (!result.IsSuccess)
        {
            StatusMessage = "注册失败：" + result.Error!.UserMessage;
            _dialogService.Error(result.Error.UserMessage);
            return;
        }

        StatusMessage = result.Value!.UserMessage;
        _dialogService.Info(result.Value.UserMessage);
        RefreshRegistrationStatus();
    }

    internal void OpenSettings()
    {
        var result = _settingsOpener.OpenDefaultApps();
        if (!result.IsSuccess)
        {
            StatusMessage = result.Error!.UserMessage;
            _dialogService.Error(result.Error.UserMessage);
        }
    }

    internal void Cleanup()
    {
        if (!_dialogService.Confirm(
                "一键卸载清理只删除 ChromeSwitch 的注册信息，不删除配置、规则或程序文件。是否继续？"))
        {
            return;
        }

        var result = _registrationService.Cleanup();
        if (!result.IsSuccess)
        {
            StatusMessage = "清理失败：" + result.Error!.UserMessage;
            _dialogService.Error(result.Error.UserMessage);
            return;
        }

        StatusMessage = result.Value!.UserMessage;
        _dialogService.Info(result.Value.UserMessage);
        RefreshRegistrationStatus();
    }

    private void PopulateCatalog(CatalogSnapshot catalog)
    {
        if (!ChromeDirty)
        {
            ChromeItems.Clear();
            foreach (var profile in catalog.ChromeProfiles)
            {
                ChromeItems.Add(new CatalogItemViewModel(
                    new OpenTarget(OpenTargetKind.ChromeProfile, profile.ProfileId),
                    profile.DisplayName,
                    profile.Subtitle,
                    _currentConfig.ChromeProfiles.Hidden.Contains(
                        profile.ProfileId,
                        StringComparer.OrdinalIgnoreCase)));
            }
        }

        if (!OtherDirty)
        {
            OtherItems.Clear();
            foreach (var browser in catalog.OtherBrowsers)
            {
                OtherItems.Add(new CatalogItemViewModel(
                    new OpenTarget(OpenTargetKind.OtherBrowser, browser.RegistrationId),
                    browser.DisplayName,
                    null,
                    _currentConfig.OtherBrowsers.Hidden.Contains(
                        browser.RegistrationId,
                        StringComparer.OrdinalIgnoreCase)));
            }
        }

        TargetOptions.Clear();
        foreach (var profile in catalog.ChromeProfiles)
        {
            TargetOptions.Add(new RuleTargetOption(
                new OpenTarget(OpenTargetKind.ChromeProfile, profile.ProfileId),
                $"Chrome：{profile.DisplayName}（{profile.ProfileId}）"));
        }

        foreach (var browser in catalog.OtherBrowsers)
        {
            TargetOptions.Add(new RuleTargetOption(
                new OpenTarget(OpenTargetKind.OtherBrowser, browser.RegistrationId),
                $"其他浏览器：{browser.DisplayName}（{browser.RegistrationId}）"));
        }
    }

    private void PopulateRules(RuleReadResult result)
    {
        Rules.Clear();
        foreach (var rule in result.Rules.OrderBy(rule => rule.Host, StringComparer.Ordinal))
        {
            var option = TargetOptions.FirstOrDefault(option =>
                option.Target.Kind == rule.Target.Kind &&
                option.Target.Id.Equals(rule.Target.Id, StringComparison.OrdinalIgnoreCase));
            if (option is null)
            {
                var kindText = rule.Target.Kind == OpenTargetKind.ChromeProfile ? "Chrome 账号" : "其他浏览器";
                option = new RuleTargetOption(rule.Target, $"当前不可用：{kindText} / {rule.Target.Id}");
                TargetOptions.Add(option);
            }

            Rules.Add(new RuleItemViewModel(rule.Host, rule.Host, rule.Target, option));
        }
    }

    private void PopulateIssues(
        ConfigReadResult config,
        RuleReadResult rules,
        IEnumerable<UserError> catalogWarnings)
    {
        LoadIssues.Clear();
        var messages = new List<string>();
        if (config.FatalError is not null)
        {
            messages.Add(config.FatalError.UserMessage);
        }

        messages.AddRange(config.Warnings.Select(warning => warning.UserMessage));
        if (rules.FatalError is not null)
        {
            messages.Add(rules.FatalError.UserMessage);
        }

        messages.AddRange(rules.Issues.Select(issue => issue.UserMessage));
        messages.AddRange(catalogWarnings.Select(warning => warning.UserMessage));
        foreach (var message in messages.Distinct())
        {
            LoadIssues.Add(message);
        }
    }

    private void RefreshRegistrationStatus()
    {
        var status = _registrationService.GetStatus(_pathProvider.ExecutablePath);
        PathChanged = status.State == RegistrationState.RegisteredDifferentPath;
        RegistrationText = status.State switch
        {
            RegistrationState.NotRegistered => "尚未注册为浏览器候选。",
            RegistrationState.RegisteredCurrent => "已注册为浏览器候选；是否默认浏览器由 Windows 设置决定。",
            RegistrationState.RegisteredDifferentPath => "程序位置已变化，请重新注册",
            RegistrationState.IncompleteOrConflict =>
                status.UserMessage ?? "注册信息不完整或存在身份冲突。",
            RegistrationState.ReadFailed =>
                status.UserMessage ?? "注册状态读取失败，请检查当前用户注册表权限。",
            _ => "注册状态未知。",
        };
    }

    private void ReportSaveFailure(string message)
    {
        StatusMessage = "设置尚未保存：" + message;
        _dialogService.Error(message);
    }

    private static bool Move(
        ObservableCollection<CatalogItemViewModel> items,
        CatalogItemViewModel item,
        int delta)
    {
        var index = items.IndexOf(item);
        var next = index + delta;
        if (index < 0 || next < 0 || next >= items.Count || index == next)
        {
            return false;
        }

        items.Move(index, next);
        return true;
    }
}

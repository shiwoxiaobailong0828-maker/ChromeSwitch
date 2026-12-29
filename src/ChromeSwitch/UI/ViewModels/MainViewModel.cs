using System.Collections.ObjectModel;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Registration;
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
    private readonly IPortableDirectoryProbe? _directoryProbe;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private AppConfig _currentConfig = AppConfig.Empty;
    private IReadOnlyList<string> _catalogIssues = [];
    private string _statusMessage = "正在加载本地设置。";
    private string _registrationText = string.Empty;
    private string _protocolStatusText = string.Empty;
    private string _testUrl = "https://example.com/";
    private string _previewError = string.Empty;
    private string _chromeDirtyText = string.Empty;
    private string _otherDirtyText = string.Empty;
    private string _ruleFilterText = string.Empty;
    private string _newSourceAppName = string.Empty;
    private RuleTargetOption? _newSourceAppTarget;
    private bool _newSourceAppSilent;
    private bool _chromeDirty;
    private bool _otherDirty;
    private bool _canSaveConfig;
    private bool _canEditRules;
    private bool _pathChanged;
    private bool _isBusy;
    private bool _previewOpen;
    private bool _stripTrackingParameters;
    private bool _autoSavePreferences;
    private bool _isProtocolRegistered;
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
        IUserDialogService dialogService,
        IPortableDirectoryProbe? directoryProbe = null)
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
        _directoryProbe = directoryProbe;
    }

    public ObservableCollection<CatalogItemViewModel> ChromeItems { get; } = [];

    public ObservableCollection<CatalogItemViewModel> OtherItems { get; } = [];

    public ObservableCollection<RuleItemViewModel> Rules { get; } = [];

    public ObservableCollection<RuleItemViewModel> FilteredRules { get; } = [];

    public ObservableCollection<SourceAppRuleItemViewModel> SourceAppRules { get; } = [];

    public ObservableCollection<string> LoadIssues { get; } = [];

    public ObservableCollection<RuleTargetOption> TargetOptions { get; } = [];

    internal string? ThemePreference => _currentConfig.Theme;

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

    public string ProtocolStatusText
    {
        get => _protocolStatusText;
        private set => SetProperty(ref _protocolStatusText, value);
    }

    public bool IsProtocolRegistered
    {
        get => _isProtocolRegistered;
        private set => SetProperty(ref _isProtocolRegistered, value);
    }

    public string ProtocolActionText => IsProtocolRegistered ? "卸载扩展协议" : "注册扩展协议 (chromeswitch://)";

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

    public string RuleFilterText
    {
        get => _ruleFilterText;
        set
        {
            if (SetProperty(ref _ruleFilterText, value ?? string.Empty))
            {
                ApplyRuleFilter();
            }
        }
    }

    public string NewSourceAppName
    {
        get => _newSourceAppName;
        set => SetProperty(ref _newSourceAppName, value ?? string.Empty);
    }

    public RuleTargetOption? NewSourceAppTarget
    {
        get => _newSourceAppTarget;
        set => SetProperty(ref _newSourceAppTarget, value);
    }

    public bool NewSourceAppSilent
    {
        get => _newSourceAppSilent;
        set => SetProperty(ref _newSourceAppSilent, value);
    }

    public bool StripTrackingParameters
    {
        get => _stripTrackingParameters;
        set => SetProperty(ref _stripTrackingParameters, value);
    }

    public bool AutoSavePreferences
    {
        get => _autoSavePreferences;
        set => SetProperty(ref _autoSavePreferences, value);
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
            StripTrackingParameters = _currentConfig.StripTrackingParameters;
            AutoSavePreferences = _currentConfig.AutoSavePreferences;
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
            PopulateSourceAppRules();
            _catalogIssues = CollectCatalogIssues(configResult, catalog.Warnings);
            PopulateIssues(rulesResult);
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

    internal async Task PersistThemeAsync(string themeValue)
    {
        if (!CanSaveConfig || _configRepository is not IAppSettingsRepository settings)
        {
            return;
        }

        var result = await settings.SaveThemeAsync(themeValue, CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            _currentConfig = result.Value!;
            StatusMessage = $"外观主题已保存（{Styles.ThemeManager.ModeDisplayText}），下次弹窗同步生效。";
        }
        else
        {
            ReportSaveFailure(result.Error!.UserMessage);
        }
    }

    internal async Task SaveStripTrackingAsync(bool enabled)
    {
        if (!CanSaveConfig || _configRepository is not IAppSettingsRepository settings)
        {
            return;
        }

        var result = await settings.SaveStripTrackingAsync(enabled, CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            _currentConfig = result.Value!;
            StripTrackingParameters = enabled;
            StatusMessage = enabled ? "已开启打开/复制链接时自动净化追踪参数。" : "已关闭追踪参数净化。";
        }
        else
        {
            StripTrackingParameters = !enabled;
            ReportSaveFailure(result.Error!.UserMessage);
        }
    }

    internal async Task SaveAutoSaveAsync(bool enabled)
    {
        if (!CanSaveConfig || _configRepository is not IAppSettingsRepository settings)
        {
            return;
        }

        var result = await settings.SaveAutoSaveAsync(enabled, CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            _currentConfig = result.Value!;
            AutoSavePreferences = enabled;
            StatusMessage = enabled ? "已开启调整顺序/隐藏时即时自动保存。" : "已切换回手动点击保存模式。";
        }
        else
        {
            AutoSavePreferences = !enabled;
            ReportSaveFailure(result.Error!.UserMessage);
        }
    }

    internal async Task AddSourceAppRuleAsync()
    {
        if (!CanSaveConfig || _configRepository is not IAppSettingsRepository settings || NewSourceAppTarget is null)
        {
            return;
        }

        var processName = SourceAppRule.NormalizeProcessName(NewSourceAppName);
        if (string.IsNullOrWhiteSpace(processName))
        {
            _dialogService.Error("请输入来源应用进程名，例如 Feishu、WeChat、OUTLOOK。");
            return;
        }

        var updated = _currentConfig.SourceAppRules
            .Where(r => !string.Equals(r.ProcessName, processName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        updated.Add(new SourceAppRule(
            processName,
            NewSourceAppTarget.Target,
            NewSourceAppSilent ? SourceAppAction.Silent : SourceAppAction.Highlight));
        var result = await settings.SaveSourceAppRulesAsync(updated, CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            _currentConfig = result.Value!;
            NewSourceAppName = string.Empty;
            PopulateSourceAppRules();
            StatusMessage = $"已保存来源应用规则：{processName} → {NewSourceAppTarget.DisplayName}";
        }
        else
        {
            ReportSaveFailure(result.Error!.UserMessage);
        }
    }

    internal async Task RemoveSourceAppRuleAsync(SourceAppRuleItemViewModel item)
    {
        if (!CanSaveConfig || _configRepository is not IAppSettingsRepository settings)
        {
            return;
        }

        var updated = _currentConfig.SourceAppRules
            .Where(r => !string.Equals(r.ProcessName, item.ProcessName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var result = await settings.SaveSourceAppRulesAsync(updated, CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            _currentConfig = result.Value!;
            PopulateSourceAppRules();
            StatusMessage = $"已删除来源应用规则：{item.ProcessName}";
        }
        else
        {
            ReportSaveFailure(result.Error!.UserMessage);
        }
    }

    internal void MoveChrome(CatalogItemViewModel item, int delta)
    {
        if (Move(ChromeItems, item, delta))
        {
            MarkChromeDirty();
        }
    }

    internal void ReorderChrome(CatalogItemViewModel source, CatalogItemViewModel target)
    {
        var oldIndex = ChromeItems.IndexOf(source);
        var newIndex = ChromeItems.IndexOf(target);
        if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex)
        {
            return;
        }

        ChromeItems.Move(oldIndex, newIndex);
        MarkChromeDirty();
    }

    internal void MoveOther(CatalogItemViewModel item, int delta)
    {
        if (Move(OtherItems, item, delta))
        {
            MarkOtherDirty();
        }
    }

    internal void ReorderOther(CatalogItemViewModel source, CatalogItemViewModel target)
    {
        var oldIndex = OtherItems.IndexOf(source);
        var newIndex = OtherItems.IndexOf(target);
        if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex)
        {
            return;
        }

        OtherItems.Move(oldIndex, newIndex);
        MarkOtherDirty();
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
        try
        {
            // Coalesce edits made during a pending automatic save. Never retry failed writes.
            do
            {
                var submittedVersion = _chromeEditVersion;
                var preferences = BuildChromePreferences();
                var result = _configRepository is IScopedConfigRepository scoped
                    ? await scoped.SaveChromePreferencesAsync(
                        preferences,
                        ChromeItems.Select(item => item.Id).ToArray(),
                        CancellationToken.None).ConfigureAwait(true)
                    : await _configRepository.SaveChromePreferencesAsync(
                        preferences,
                        CancellationToken.None).ConfigureAwait(true);
                if (!result.IsSuccess)
                {
                    ChromeDirty = true;
                    ChromeDirtyText = "Chrome 账号顺序或隐藏状态尚未保存。";
                    ReportSaveFailure(result.Error!.UserMessage);
                    return;
                }

                _currentConfig = result.Value!;
                if (submittedVersion == _chromeEditVersion)
                {
                    ChromeDirty = false;
                    ChromeDirtyText = "Chrome 账号设置已保存。";
                    return;
                }
            }
            while (AutoSavePreferences && CanSaveChrome);

            ChromeDirty = true;
            ChromeDirtyText = "保存期间又有新的 Chrome 修改，最新修改尚未保存。";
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
        try
        {
            // Coalesce edits made during a pending automatic save. Never retry failed writes.
            do
            {
                var submittedVersion = _otherEditVersion;
                var preferences = BuildOtherPreferences();
                var result = _configRepository is IScopedConfigRepository scoped
                    ? await scoped.SaveOtherBrowserPreferencesAsync(
                        preferences,
                        OtherItems.Select(item => item.Id).ToArray(),
                        CancellationToken.None).ConfigureAwait(true)
                    : await _configRepository.SaveOtherBrowserPreferencesAsync(
                        preferences,
                        CancellationToken.None).ConfigureAwait(true);
                if (!result.IsSuccess)
                {
                    OtherDirty = true;
                    OtherDirtyText = "其他浏览器顺序或隐藏状态尚未保存。";
                    ReportSaveFailure(result.Error!.UserMessage);
                    return;
                }

                _currentConfig = result.Value!;
                if (submittedVersion == _otherEditVersion)
                {
                    OtherDirty = false;
                    OtherDirtyText = "其他浏览器设置已保存。";
                    return;
                }
            }
            while (AutoSavePreferences && CanSaveOther);

            OtherDirty = true;
            OtherDirtyText = "保存期间又有新的其他浏览器修改，最新修改尚未保存。";
        }
        finally
        {
            _otherSaving = false;
        }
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
            null,
            target.Target,
            target);
    }

    internal async Task SaveRuleAsync()
    {
        if (!CanEditRules || EditorRule is null || EditorRule.SelectedTarget is null)
        {
            return;
        }

        var patternText = EditorRule.EditHost?.Trim() ?? string.Empty;
        string normalizedHost;
        string? normalizedPath;
        if (_hostNameNormalizer is HostNameNormalizer extended)
        {
            var patternResult = extended.NormalizeRulePattern(patternText);
            if (!patternResult.IsSuccess)
            {
                StatusMessage = "规则未保存：" + patternResult.Error!.UserMessage;
                _dialogService.Error(patternResult.Error.UserMessage);
                return;
            }

            normalizedHost = patternResult.Value.Host;
            normalizedPath = patternResult.Value.PathPrefix;
        }
        else
        {
            var host = _hostNameNormalizer.NormalizeRuleHost(patternText);
            if (!host.IsSuccess)
            {
                StatusMessage = "规则未保存：" + host.Error!.UserMessage;
                _dialogService.Error(host.Error.UserMessage);
                return;
            }

            normalizedHost = host.Value!;
            normalizedPath = null;
        }

        var newPattern = normalizedPath is null ? normalizedHost : $"{normalizedHost}{normalizedPath}";
        var isAdvanced = normalizedPath is not null || normalizedHost.StartsWith("*.", StringComparison.Ordinal) ||
                         EditorRule.OriginalPattern.Contains('/') || EditorRule.OriginalPattern.StartsWith("*.", StringComparison.Ordinal);

        OperationResult<DomainRule> result;
        if (EditorRule.OriginalPattern.Length > 0 && EditorRule.OriginalPattern != newPattern)
        {
            if (isAdvanced && _ruleRepository is IRulePatternRepository patternRepo)
            {
                result = await patternRepo.RenamePatternAsync(
                    EditorRule.OriginalPattern,
                    newPattern,
                    EditorRule.SelectedTarget.Target,
                    CancellationToken.None).ConfigureAwait(true);
            }
            else if (_ruleRepository is IRuleRenameRepository renameRepository)
            {
                result = await renameRepository.RenameAsync(
                    EditorRule.OriginalHost,
                    normalizedHost,
                    EditorRule.SelectedTarget.Target,
                    CancellationToken.None).ConfigureAwait(true);
            }
            else
            {
                StatusMessage = "规则未保存：当前存储不支持原子修改规则。";
                _dialogService.Error(StatusMessage);
                return;
            }
        }
        else if (isAdvanced && _ruleRepository is IRulePatternRepository patternUpsertRepo)
        {
            result = await patternUpsertRepo.UpsertPatternAsync(
                newPattern,
                EditorRule.SelectedTarget.Target,
                CancellationToken.None).ConfigureAwait(true);
        }
        else
        {
            result = await _ruleRepository.UpsertAsync(
                normalizedHost,
                EditorRule.SelectedTarget.Target,
                CancellationToken.None).ConfigureAwait(true);
        }

        if (!result.IsSuccess)
        {
            StatusMessage = "规则未保存：" + result.Error!.UserMessage;
            _dialogService.Error(result.Error.UserMessage);
            return;
        }

        await RefreshRulesAsync("规则已保存。", newPattern).ConfigureAwait(true);
    }

    internal async Task DeleteRuleAsync()
    {
        if (!CanEditRules || EditorRule is null || EditorRule.OriginalPattern.Length == 0)
        {
            return;
        }

        if (!_dialogService.Confirm("确定删除当前分流规则吗？此操作不会删除浏览器账号。"))
        {
            return;
        }

        var isAdvanced = EditorRule.OriginalPattern.Contains('/') ||
                         EditorRule.OriginalPattern.StartsWith("*.", StringComparison.Ordinal);
        var result = isAdvanced && _ruleRepository is IRulePatternRepository patternRepo
            ? await patternRepo.DeletePatternAsync(EditorRule.OriginalPattern, CancellationToken.None).ConfigureAwait(true)
            : await _ruleRepository.DeleteAsync(EditorRule.OriginalHost, CancellationToken.None).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            StatusMessage = "规则未删除：" + result.Error!.UserMessage;
            _dialogService.Error(result.Error.UserMessage);
            return;
        }

        await RefreshRulesAsync("规则已删除。").ConfigureAwait(true);
    }

    internal async Task ExportRulesAsync(string filePath)
    {
        if (_ruleRepository is not IRuleImportExportRepository ioRepo)
        {
            _dialogService.Error("当前规则存储不支持导出。");
            return;
        }

        var result = await ioRepo.ExportRulesAsync(filePath, CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            StatusMessage = $"已导出 {result.Value} 条规则到 {System.IO.Path.GetFileName(filePath)}。";
            _dialogService.Info(StatusMessage);
        }
        else
        {
            ReportSaveFailure(result.Error!.UserMessage);
        }
    }

    internal async Task ImportRulesAsync(string filePath)
    {
        if (!CanEditRules || _ruleRepository is not IRuleImportExportRepository ioRepo)
        {
            _dialogService.Error("当前规则不可写或不支持导入。");
            return;
        }

        var result = await ioRepo.ImportRulesAsync(filePath, CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            var s = result.Value!;
            StatusMessage = $"导入完成：新增 {s.Added} 条，更新 {s.Updated} 条，跳过无效 {s.Skipped} 条。";
            _dialogService.Info(StatusMessage);
            await RefreshRulesAsync(StatusMessage).ConfigureAwait(true);
        }
        else
        {
            ReportSaveFailure(result.Error!.UserMessage);
        }
    }

    internal async Task PreviewAsync(Func<ValidatedUrl, ValidatedUrl?>? confirmRedirect = null)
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
            var target = confirmRedirect == null ? validated.Value : confirmRedirect(validated.Value!);
            if (target == null) return;
            var plan = await _startupCoordinator.CreatePlanAsync(
                StartupInput.Url(target.OriginalText, StartupSource.ManagementPreview),
                shiftPressed: false,
                CancellationToken.None).ConfigureAwait(true);
            if (plan.Kind != StartupPlanKind.ShowPicker)
            {
                PreviewError = plan.Error?.UserMessage ?? "无法创建管理预览。";
                return;
            }

            // A settings request only returns to the existing editor. Nothing was saved.
            if (await _pickerDialogService.ShowAsync(plan).ConfigureAwait(true) != PickerExit.OpenManagement)
            {
                await RefreshAsync().ConfigureAwait(true);
            }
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

    internal void ToggleProtocolRegistration()
    {
        if (_registrationService is not WindowsRegistrationService windowsReg)
        {
            _dialogService.Error("当前环境不支持注册扩展协议。");
            return;
        }

        var result = IsProtocolRegistered
            ? windowsReg.CleanupProtocol()
            : windowsReg.RegisterProtocol(_pathProvider.ExecutablePath);
        if (!result.IsSuccess)
        {
            StatusMessage = "扩展协议操作失败：" + result.Error!.UserMessage;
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
                        StringComparer.OrdinalIgnoreCase),
                    avatarFilePath: profile.AvatarFilePath,
                    highlightColorArgb: profile.HighlightColorArgb));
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
                    browser.Subtitle,
                    _currentConfig.OtherBrowsers.Hidden.Contains(
                        browser.RegistrationId,
                        StringComparer.OrdinalIgnoreCase),
                    avatarFilePath: browser.AvatarFilePath,
                    iconExecutablePath: browser.ExecutablePath,
                    highlightColorArgb: browser.HighlightColorArgb));
            }
        }

        var previousTarget = NewSourceAppTarget?.Target;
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

        NewSourceAppTarget = TargetOptions.FirstOrDefault(option => option.Target == previousTarget)
            ?? TargetOptions.FirstOrDefault();
    }

    // Editing rules must not replace the account rows and their loaded avatars.
    private async Task RefreshRulesAsync(string successMessage, string? savedPattern = null)
    {
        await _refreshLock.WaitAsync().ConfigureAwait(true);
        try
        {
            var result = await _ruleRepository.LoadAsync(CancellationToken.None).ConfigureAwait(true);
            CanEditRules = result.FatalError is null;
            SelectedRule = null;
            PopulateRules(result);
            PopulateIssues(result);
            StatusMessage = result.FatalError?.UserMessage ?? successMessage;
            if (savedPattern is not null && CanEditRules)
            {
                var saved = Rules.FirstOrDefault(rule => rule.Pattern == savedPattern);
                if (saved is not null && !FilteredRules.Contains(saved))
                {
                    RuleFilterText = string.Empty;
                }

                SelectedRule = saved;
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private void PopulateRules(RuleReadResult result)
    {
        Rules.Clear();
        foreach (var rule in result.Rules.OrderBy(rule => rule.Pattern, StringComparer.Ordinal))
        {
            var option = FindOrCreateTargetOption(rule.Target);
            Rules.Add(new RuleItemViewModel(rule.Host, rule.Host, rule.PathPrefix, rule.Target, option));
        }

        ApplyRuleFilter();
    }

    private void PopulateSourceAppRules()
    {
        SourceAppRules.Clear();
        foreach (var rule in _currentConfig.SourceAppRules.OrderBy(r => r.ProcessName, StringComparer.OrdinalIgnoreCase))
        {
            var option = FindOrCreateTargetOption(rule.Target);
            SourceAppRules.Add(new SourceAppRuleItemViewModel(rule, option.DisplayName));
        }
    }

    private RuleTargetOption FindOrCreateTargetOption(OpenTarget target)
    {
        var option = TargetOptions.FirstOrDefault(o =>
            o.Target.Kind == target.Kind &&
            o.Target.Id.Equals(target.Id, StringComparison.OrdinalIgnoreCase));
        if (option is null)
        {
            var kindText = target.Kind == OpenTargetKind.ChromeProfile ? "Chrome 账号" : "其他浏览器";
            option = new RuleTargetOption(target, $"当前不可用：{kindText} / {target.Id}");
            TargetOptions.Add(option);
        }

        return option;
    }

    private void ApplyRuleFilter()
    {
        FilteredRules.Clear();
        var query = _ruleFilterText.Trim();
        foreach (var rule in Rules)
        {
            if (query.Length == 0 ||
                rule.Pattern.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                rule.DisplayTarget.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                FilteredRules.Add(rule);
            }
        }
    }

    private IReadOnlyList<string> CollectCatalogIssues(
        ConfigReadResult config,
        IEnumerable<UserError> catalogWarnings)
    {
        var messages = new List<string>();
        if (_directoryProbe is not null && !_directoryProbe.IsWritable())
        {
            messages.Add("当前程序目录不可写，配置与规则将无法保存。请将 ChromeSwitch.exe 移动到普通用户可写目录（如 D:\\Tools\\ChromeSwitch\\）。");
        }

        if (config.FatalError is not null)
        {
            messages.Add(config.FatalError.UserMessage);
        }

        messages.AddRange(config.Warnings.Select(warning => warning.UserMessage));
        messages.AddRange(catalogWarnings.Select(warning => warning.UserMessage));
        return messages;
    }

    private void PopulateIssues(RuleReadResult rules)
    {
        LoadIssues.Clear();
        var messages = new List<string>(_catalogIssues);
        if (rules.FatalError is not null)
        {
            messages.Add(rules.FatalError.UserMessage);
        }

        messages.AddRange(rules.Issues.Select(issue => issue.UserMessage));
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

        if (_registrationService is WindowsRegistrationService windowsReg)
        {
            IsProtocolRegistered = windowsReg.IsProtocolRegistered(_pathProvider.ExecutablePath);
            ProtocolStatusText = IsProtocolRegistered
                ? "chromeswitch:// 扩展协议已注册"
                : "chromeswitch:// 扩展协议未注册（可选，用于浏览器换号插件）";
        }
        else
        {
            IsProtocolRegistered = false;
            ProtocolStatusText = string.Empty;
        }

        Notify(nameof(ProtocolActionText));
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

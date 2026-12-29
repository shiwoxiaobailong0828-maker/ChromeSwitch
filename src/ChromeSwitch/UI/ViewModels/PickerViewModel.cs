using System.Collections.ObjectModel;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.UI.Services;

namespace ChromeSwitch.UI.ViewModels;

internal enum PickerState
{
    Selecting,
    Submitting,
    Completed,
    Cancelled,
}

internal sealed class PickerFinishedEventArgs : EventArgs
{
    internal PickerFinishedEventArgs(bool rulesChanged)
    {
        RulesChanged = rulesChanged;
    }

    public bool RulesChanged { get; }
}

internal sealed class PickerViewModel : ViewModelBase
{
    private readonly ILinkHandlingService _linkHandlingService;
    private readonly IClipboardService _clipboardService;
    private readonly IUserDialogService _dialogService;
    private readonly IReadOnlyList<TargetItemViewModel> _allItems;
    private int _state = (int)PickerState.Selecting;
    private TargetItemViewModel? _selectedItem;
    private bool _rememberHost;
    private bool _isOtherExpanded;
    private readonly DualController? _dual;
    internal DualSettings Settings { get; }
    public bool Paired => Settings.Paired;
    private int AvailableSlots => ChromeItems.Count(x => Settings.Slot(x.Id) >= 0);
    public bool UseTiles => IsCompact && AvailableSlots == 2;
    public bool CanOpenBoth => Paired && Settings.AllowBoth && AvailableSlots == 2;
    public bool CanSplit => CanOpenBoth && Settings.AllowSplit;
    public string PairHint => $"双开  {Settings.Keys[2]}";
    public string SplitHint => $"分屏  {Settings.Keys[3]}";
    public string CopyHint => Paired ? Settings.Keys[4].ToString() : "C";
    public string PrivateHint => Paired ? Settings.Keys[5].ToString() : "I";
    public string RememberHint => Paired ? Settings.Keys[6].ToString() : "R";
    public string PairLabel => $"A · {Settings.Keys[0]}     B · {Settings.Keys[1]}";
    private bool IsCompact => Paired && Settings.Compact && !IsSearchOpen && !IsOtherExpanded && AvailableSlots > 0;
    private bool _isSearchOpen;
    private string _searchText = string.Empty;

    internal PickerViewModel(
        PickerSession session,
        CatalogSnapshot catalog,
        bool canRememberHost,
        IEnumerable<UserError> warnings,
        ILinkHandlingService linkHandlingService,
        IClipboardService clipboardService,
        IUserDialogService dialogService,
        DualController? dual = null,
        DualSettings? settings = null)
    {
        _dual = dual;
        Settings = settings ?? dual?.Settings ?? new();
        Session = session ?? throw new ArgumentNullException(nameof(session));
        ArgumentNullException.ThrowIfNull(catalog);
        _linkHandlingService = linkHandlingService ??
            throw new ArgumentNullException(nameof(linkHandlingService));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        CanRememberHost = canRememberHost;
        Host = session.Url.DisplayHost;
        DisplayUrl = ShortenUrl(session.Url.OriginalText);
        PathPreview = BuildPathPreview(session.Url);
        ShowTrackingBadge = session.StripTrackingParameters && UrlSanitizer.HasTrackingParameters(session.Url);

        ChromeItems = new ObservableCollection<TargetItemViewModel>(
            catalog.VisibleChromeProfiles.OrderBy(p => Settings.Slot(p.ProfileId) switch
            {
                0 => 0, 1 => 1, _ => 2
            }).Select((profile, index) => new TargetItemViewModel(
                new OpenTarget(OpenTargetKind.ChromeProfile, profile.ProfileId),
                profile.DisplayName,
                profile.Subtitle,
                profile.AvatarFilePath,
                null,
                index + 1,
                profile.HighlightColorArgb,
                supportsPrivate: true)));
        OtherItems = new ObservableCollection<TargetItemViewModel>(
            catalog.VisibleOtherBrowsers.Select((browser, index) => new TargetItemViewModel(
                new OpenTarget(OpenTargetKind.OtherBrowser, browser.RegistrationId),
                browser.DisplayName,
                browser.Subtitle,
                browser.AvatarFilePath,
                browser.ExecutablePath,
                ChromeItems.Count + index + 1,
                browser.HighlightColorArgb,
                supportsPrivate: BrowserIncognitoSupport.SupportsPrivateWindow(browser.ExecutablePath))));

        _allItems = ChromeItems.Concat(OtherItems).ToArray();
        DisplayedChromeItems = new ObservableCollection<TargetItemViewModel>(ChromeItems);
        DisplayedOtherItems = new ObservableCollection<TargetItemViewModel>(OtherItems);

        TargetItemViewModel? highlighted = null;
        if (session.HighlightedTarget is not null)
        {
            highlighted = _allItems.FirstOrDefault(item =>
                item.Target.Kind == session.HighlightedTarget.Kind &&
                string.Equals(item.Target.Id, session.HighlightedTarget.Id, StringComparison.OrdinalIgnoreCase));
        }

        SelectedItem = highlighted ?? ChromeItems.FirstOrDefault() ?? OtherItems.FirstOrDefault();
        _isOtherExpanded = (ChromeItems.Count == 0 && OtherItems.Count > 0) ||
                           (highlighted is { IsChrome: false });
        if (Paired)
        {
            if (highlighted != null && (!highlighted.IsChrome || Settings.Slot(highlighted.Id) < 0) ||
                ChromeItems.All(x => Settings.Slot(x.Id) < 0)) _isOtherExpanded = true;
            ApplySearchFilter();
        }
        SourceAppBadge = string.IsNullOrWhiteSpace(session.SourceAppName)
            ? string.Empty
            : $"来自 {session.SourceAppName}";

        EmptyHint = session.Origin == PickerOrigin.ManagementPreview
            ? "没有可用账号或浏览器，请返回管理窗口调整。"
            : "没有可用账号或浏览器。点击右上角齿轮进入管理中心，或按 Esc 退出。";
        var messages = warnings
            .Where(warning => warning.Code != "BROWSER_DUPLICATE")
            .Select(warning => warning.UserMessage)
            .Distinct()
            .ToList();
        if (Paired && AvailableSlots < 2)
            messages.Insert(0, "配对账号已隐藏或不可用，相应快捷键已停用。请到管理中心检查。");
        if (session.ForcedByShift)
        {
            messages.Insert(0, "已按 Shift 跳过本次自动分流，原规则未改变。");
        }

        if (session.ForcedByProtocol)
        {
            messages.Insert(0, "由浏览器扩展唤起，请手动选择目标账号或浏览器。");
        }

        Notice = string.Join(Environment.NewLine, messages);
    }

    internal event EventHandler<PickerFinishedEventArgs>? Finished;

    public PickerSession Session { get; }

    public ObservableCollection<TargetItemViewModel> ChromeItems { get; }

    public ObservableCollection<TargetItemViewModel> OtherItems { get; }

    public ObservableCollection<TargetItemViewModel> DisplayedChromeItems { get; }

    public ObservableCollection<TargetItemViewModel> DisplayedOtherItems { get; }

    public string Host { get; }

    public string DisplayUrl { get; }

    public string PathPreview { get; }

    public bool ShowUrlDetails => PathPreview.Length > 0 || HasSourceAppBadge;

    public string SourceAppBadge { get; }

    public bool HasSourceAppBadge => SourceAppBadge.Length > 0;

    public bool ShowTrackingBadge { get; }

    public string Notice { get; }

    public bool HasNotice => Notice.Length > 0;

    public string EmptyHint { get; }

    public bool HasTargets => _allItems.Count > 0;

    public bool ShowEmptyState => !HasTargets;

    public bool HasSearchEmptyState => HasTargets && DisplayedChromeItems.Count == 0 && DisplayedOtherItems.Count == 0;

    public bool HasOtherItems => DisplayedOtherItems.Count > 0;

    public bool ShowExpandToggle => !IsSearchOpen && DisplayedChromeItems.Count > 0 &&
        (OtherItems.Count > 0 || Paired && Settings.Compact && AvailableSlots > 0 && ChromeItems.Any(x => Settings.Slot(x.Id) < 0));

    public bool ShowOtherItems => DisplayedOtherItems.Count > 0 && (IsOtherExpanded || IsSearchOpen || DisplayedChromeItems.Count == 0);

    public string OtherToggleText => Paired && Settings.Compact
        ? (IsOtherExpanded ? "收起其他账号和浏览器  ▲" : "所有账号和浏览器  ▼")
        : IsOtherExpanded
        ? $"收起其他浏览器 ({DisplayedOtherItems.Count}) ▲"
        : $"其他浏览器 ({DisplayedOtherItems.Count}) ▼";

    public bool IsOtherExpanded
    {
        get => _isOtherExpanded;
        set
        {
            if (SetProperty(ref _isOtherExpanded, value))
            {
                Notify(nameof(ShowOtherItems));
                if (Paired && Settings.Compact) ApplySearchFilter();
                Notify(nameof(OtherToggleText));
            }
        }
    }

    public bool IsSearchOpen
    {
        get => _isSearchOpen;
        set
        {
            if (SetProperty(ref _isSearchOpen, value))
            {
                Notify(nameof(ShowExpandToggle));
                Notify(nameof(ShowOtherItems));
                if (Paired && Settings.Compact) ApplySearchFilter();
                if (!value && _searchText.Length > 0)
                {
                    SearchText = string.Empty;
                }
            }
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                ApplySearchFilter();
            }
        }
    }

    public string CancelText => IsPreview ? "返回管理" : "退出";

    public bool ShowEscBadge => !IsPreview;

    public bool CanIncognito => ChromeItems.Count > 0;

    public bool CanPrivateSelected =>
        SelectedItem is not null && (SelectedItem.IsChrome || SelectedItem.SupportsPrivate);

    public bool CanRememberHost { get; }

    public bool IsPreview => Session.Origin == PickerOrigin.ManagementPreview;

    internal PickerState State => (PickerState)Volatile.Read(ref _state);

    internal PickerExit Exit { get; private set; } = PickerExit.Close;

    public bool CanOpenManagement => State == PickerState.Selecting;

    public TargetItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (_selectedItem is not null)
            {
                _selectedItem.IsSelected = false;
            }

            SetProperty(ref _selectedItem, value);
            if (value is not null)
            {
                value.IsSelected = true;
            }

            Notify(nameof(CanPrivateSelected));
        }
    }

    public bool RememberHost
    {
        get => _rememberHost;
        set => SetProperty(ref _rememberHost, value);
    }

    private IReadOnlyList<TargetItemViewModel> ActiveItems =>
        IsCompact ? DisplayedChromeItems.ToArray() : DisplayedChromeItems.Concat(DisplayedOtherItems).ToArray();

    internal void OpenSearch()
    {
        IsSearchOpen = true;
    }

    internal void CloseSearch()
    {
        if (Paired && SelectedItem != null && (!SelectedItem.IsChrome || Settings.Slot(SelectedItem.Id) < 0))
            IsOtherExpanded = true;
        IsSearchOpen = false;
        if (SelectedItem is { IsChrome: false })
        {
            IsOtherExpanded = true;
        }
    }

    internal void ToggleRememberHost()
    {
        if (CanRememberHost)
        {
            RememberHost = !RememberHost;
        }
    }

    internal void MoveSelection(int delta)
    {
        var active = ActiveItems;
        if (State != PickerState.Selecting || active.Count == 0)
        {
            return;
        }

        var current = SelectedItem is null ? -1 : active.ToList().IndexOf(SelectedItem);
        var next = (current + delta) % active.Count;
        if (next < 0)
        {
            next += active.Count;
        }

        SelectedItem = active[next];
        if (SelectedItem is { IsChrome: false })
        {
            IsOtherExpanded = true;
        }
    }

    internal void ToggleOtherExpanded()
    {
        if (!ShowExpandToggle)
        {
            return;
        }

        IsOtherExpanded = !IsOtherExpanded;
        if (!IsOtherExpanded && SelectedItem is { IsChrome: false })
        {
            SelectedItem = DisplayedChromeItems[0];
        }
    }

    internal Task SelectNumberAsync(int number, bool incognito)
    {
        var item = ActiveItems.FirstOrDefault(i => i.Number == number);
        return item == null ? Task.CompletedTask : SelectItemAsync(item, incognito);
    }

    internal Task SelectNumberWithPrivateAsync(int number, bool privateMode)
    {
        var item = ActiveItems.FirstOrDefault(i => i.Number == number);
        if (item == null) return Task.CompletedTask;
        if (privateMode && !item.IsChrome && item.SupportsPrivate)
        {
            return SelectItemWithModeAsync(item, LaunchMode.Private);
        }

        return SelectItemAsync(item, privateMode);
    }

    internal async Task OpenBothAsync(bool split)
    {
        if (_dual == null || !CanOpenBoth || split && !CanSplit || !BeginSubmit()) return;
        try
        {
            if ((await _dual.OpenAsync(Session.Url, layout: split ? Settings.Layout : null)).Any)
                Complete(false);
        }
        finally
        {
            if (State == PickerState.Submitting) ResetToSelecting();
        }
    }

    internal Task OpenSelectedAsync()
    {
        return SelectedItem is null ? Task.CompletedTask : SelectItemAsync(SelectedItem, false);
    }

    internal Task OpenIncognitoAsync()
    {
        var target = SelectedItem?.IsChrome == true
            ? SelectedItem
            : ChromeItems.FirstOrDefault();
        return target is null ? Task.CompletedTask : SelectItemAsync(target, true);
    }

    internal Task OpenPrivateAsync()
    {
        if (SelectedItem is not null)
        {
            if (SelectedItem.IsChrome)
            {
                return SelectItemWithModeAsync(SelectedItem, LaunchMode.Incognito);
            }

            if (SelectedItem.SupportsPrivate)
            {
                return SelectItemWithModeAsync(SelectedItem, LaunchMode.Private);
            }
        }

        // The keyboard shortcut must respect the same disabled state as the button.
        return Task.CompletedTask;
    }

    internal Task SelectItemAsync(TargetItemViewModel item, bool incognito)
    {
        return SelectItemWithModeAsync(item, incognito ? LaunchMode.Incognito : LaunchMode.Normal);
    }

    internal async Task SelectItemWithModeAsync(TargetItemViewModel item, LaunchMode mode)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (mode == LaunchMode.Incognito && !item.IsChrome)
        {
            await WarnIncognitoUnsupported().ConfigureAwait(true);
            return;
        }

        if (!BeginSubmit())
        {
            return;
        }

        SelectedItem = item;
        try
        {
            var result = await _linkHandlingService.CompleteSelectionAsync(
                Session,
                item.Target,
                mode == LaunchMode.Normal && RememberHost && CanRememberHost,
                mode,
                CancellationToken.None).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                Complete(result.Value!.RuleSaved);
                return;
            }

            var error = result.Error!;
            if (IsRuleSaveFailure(error.Code))
            {
                _dialogService.Error(error.UserMessage);
                ResetToSelecting();
                return;
            }

            _dialogService.Error(error.UserMessage);
            Complete(error.Code.EndsWith("_RULE_SAVED", StringComparison.Ordinal));
        }
        catch (OperationCanceledException)
        {
            ResetToSelecting();
        }
    }

    internal async Task CopyAsync()
    {
        if (!BeginSubmit())
        {
            return;
        }

        var copyUrl = UrlSanitizer.ApplyIfNeeded(Session.Url, Session.StripTrackingParameters).OriginalText;
        var result = _clipboardService.Copy(copyUrl);
        if (result.IsSuccess)
        {
            Complete(rulesChanged: false);
            return;
        }

        _dialogService.Error(result.Error!.UserMessage);
        ResetToSelecting();
    }

    internal void Cancel() => CancelSelection(PickerExit.Close);

    internal void OpenManagement() => CancelSelection(PickerExit.OpenManagement);

    private void CancelSelection(PickerExit exit)
    {
        if (Interlocked.CompareExchange(
                ref _state,
                (int)PickerState.Cancelled,
                (int)PickerState.Selecting) != (int)PickerState.Selecting)
        {
            return;
        }

        Exit = exit;
        NotifyState();
        Finished?.Invoke(this, new PickerFinishedEventArgs(rulesChanged: false));
    }

    internal void ClearResources()
    {
        foreach (var item in _allItems)
        {
            item.Image = null;
        }

        ChromeItems.Clear();
        OtherItems.Clear();
        DisplayedChromeItems.Clear();
        DisplayedOtherItems.Clear();
        SelectedItem = null;
        Finished = null;
    }

    private void ApplySearchFilter()
    {
        var query = _searchText.Trim();
        bool Matches(TargetItemViewModel item) =>
            query.Length == 0 ||
            item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (item.Subtitle?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            item.Id.Contains(query, StringComparison.OrdinalIgnoreCase);

        var matchedChrome = ChromeItems.Where(item => !IsCompact || Settings.Slot(item.Id) >= 0).Where(Matches).ToArray();
        var matchedOther = OtherItems.Where(Matches).ToArray();

        DisplayedChromeItems.Clear();
        DisplayedOtherItems.Clear();
        var number = Paired ? 3 : 1;
        foreach (var item in matchedChrome)
        {
            var slot = Settings.Slot(item.Id);
            item.Number = slot >= 0 ? slot + 1 : number++;
            item.Shortcut = slot >= 0 ? Settings.Keys[slot].ToString() : item.Number.ToString();
            DisplayedChromeItems.Add(item);
        }

        foreach (var item in matchedOther)
        {
            item.Number = number++;
            DisplayedOtherItems.Add(item);
        }

        var active = ActiveItems;
        if (SelectedItem is null || !active.Contains(SelectedItem))
        {
            SelectedItem = active.FirstOrDefault();
        }

        Notify(nameof(UseTiles));
        Notify(nameof(HasSearchEmptyState));
        Notify(nameof(HasOtherItems));
        Notify(nameof(ShowExpandToggle));
        Notify(nameof(ShowOtherItems));
        Notify(nameof(OtherToggleText));
    }

    private bool BeginSubmit()
    {
        var acquired = Interlocked.CompareExchange(
            ref _state,
            (int)PickerState.Submitting,
            (int)PickerState.Selecting) == (int)PickerState.Selecting;
        if (acquired)
        {
            NotifyState();
        }

        return acquired;
    }

    private async Task WarnIncognitoUnsupported()
    {
        if (!BeginSubmit())
        {
            return;
        }

        _dialogService.Warning("无痕模式仅支持 Chrome 账号。");
        ResetToSelecting();
        await Task.CompletedTask;
    }

    private void Complete(bool rulesChanged)
    {
        Volatile.Write(ref _state, (int)PickerState.Completed);
        NotifyState();
        Finished?.Invoke(this, new PickerFinishedEventArgs(rulesChanged));
    }

    private void ResetToSelecting()
    {
        Volatile.Write(ref _state, (int)PickerState.Selecting);
        NotifyState();
    }

    private void NotifyState()
    {
        Notify(nameof(State));
        Notify(nameof(CanOpenManagement));
    }

    private static bool IsRuleSaveFailure(string code)
    {
        return code.StartsWith("JSON_", StringComparison.Ordinal) ||
               code.StartsWith("LOCK_", StringComparison.Ordinal) ||
               code.StartsWith("CONFIG_", StringComparison.Ordinal) ||
               code is "URL_HOST" or "RULE_TARGET" or "RULE_INVALID";
    }

    private static string BuildPathPreview(ValidatedUrl url)
    {
        var uri = url.ParsedUri;
        var pathAndQuery = uri.PathAndQuery;
        if (string.IsNullOrEmpty(pathAndQuery) || pathAndQuery == "/")
        {
            return string.Empty;
        }

        return pathAndQuery.Length <= 88
            ? pathAndQuery
            : pathAndQuery[..56] + "…" + pathAndQuery[^28..];
    }

    private static string ShortenUrl(string original)
    {
        const int maximum = 180;
        return original.Length <= maximum
            ? original
            : original[..110] + "…" + original[^60..];
    }
}

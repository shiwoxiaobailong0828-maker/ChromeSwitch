using System.Collections.ObjectModel;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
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
    private readonly IReadOnlyList<TargetItemViewModel> _visibleItems;
    private int _state = (int)PickerState.Selecting;
    private TargetItemViewModel? _selectedItem;
    private bool _rememberHost;
    private bool _isOtherExpanded;

    internal PickerViewModel(
        PickerSession session,
        CatalogSnapshot catalog,
        bool canRememberHost,
        IEnumerable<UserError> warnings,
        ILinkHandlingService linkHandlingService,
        IClipboardService clipboardService,
        IUserDialogService dialogService)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        ArgumentNullException.ThrowIfNull(catalog);
        _linkHandlingService = linkHandlingService ??
            throw new ArgumentNullException(nameof(linkHandlingService));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        CanRememberHost = canRememberHost;
        Host = session.Url.DisplayHost;
        DisplayUrl = ShortenUrl(session.Url.OriginalText);
        ChromeItems = new ObservableCollection<TargetItemViewModel>(
            catalog.VisibleChromeProfiles.Select((profile, index) => new TargetItemViewModel(
                new OpenTarget(OpenTargetKind.ChromeProfile, profile.ProfileId),
                profile.DisplayName,
                profile.Subtitle,
                profile.AvatarFilePath,
                null,
                index + 1)));
        OtherItems = new ObservableCollection<TargetItemViewModel>(
            catalog.VisibleOtherBrowsers.Select((browser, index) => new TargetItemViewModel(
                new OpenTarget(OpenTargetKind.OtherBrowser, browser.RegistrationId),
                browser.DisplayName,
                null,
                null,
                browser.ExecutablePath,
                ChromeItems.Count + index + 1)));
        _visibleItems = ChromeItems.Concat(OtherItems).ToArray();
        SelectedItem = ChromeItems.FirstOrDefault() ?? OtherItems.FirstOrDefault();
        _isOtherExpanded = ChromeItems.Count == 0 && OtherItems.Count > 0;
        EmptyHint = session.Origin == PickerOrigin.ManagementPreview
            ? "没有可用账号或浏览器，请返回管理窗口调整。"
            : "没有可用账号或浏览器。请退出后双击 ChromeSwitch 进入管理。";
        var messages = warnings
            .Where(warning => warning.Code != "BROWSER_DUPLICATE")
            .Select(warning => warning.UserMessage)
            .Distinct()
            .ToList();
        if (session.ForcedByShift)
        {
            messages.Insert(0, "已按 Shift 跳过本次自动分流，原规则未改变。");
        }

        Notice = string.Join(Environment.NewLine, messages);
    }

    internal event EventHandler<PickerFinishedEventArgs>? Finished;

    public PickerSession Session { get; }

    public ObservableCollection<TargetItemViewModel> ChromeItems { get; }

    public ObservableCollection<TargetItemViewModel> OtherItems { get; }

    public string Host { get; }

    public string DisplayUrl { get; }

    public string Notice { get; }

    public bool HasNotice => Notice.Length > 0;

    public string EmptyHint { get; }

    public bool HasTargets => _visibleItems.Count > 0;

    public bool ShowEmptyState => !HasTargets;

    public bool HasOtherItems => OtherItems.Count > 0;

    public bool ShowExpandToggle => ChromeItems.Count > 0 && OtherItems.Count > 0;

    public bool ShowOtherItems => OtherItems.Count > 0 && IsOtherExpanded;

    public string OtherToggleText => IsOtherExpanded
        ? $"收起其他浏览器 ({OtherItems.Count}) ▲"
        : $"其他浏览器 ({OtherItems.Count}) ▼";

    public bool IsOtherExpanded
    {
        get => _isOtherExpanded;
        set
        {
            if (SetProperty(ref _isOtherExpanded, value))
            {
                Notify(nameof(ShowOtherItems));
                Notify(nameof(OtherToggleText));
            }
        }
    }

    public string CancelText => IsPreview ? "返回管理" : "退出";

    public bool ShowEscBadge => !IsPreview;

    public bool CanIncognito => ChromeItems.Count > 0;

    public bool CanRememberHost { get; }

    public bool IsPreview => Session.Origin == PickerOrigin.ManagementPreview;

    internal PickerState State => (PickerState)Volatile.Read(ref _state);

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
        }
    }

    public bool RememberHost
    {
        get => _rememberHost;
        set => SetProperty(ref _rememberHost, value);
    }

    internal void MoveSelection(int delta)
    {
        if (State != PickerState.Selecting || _visibleItems.Count == 0)
        {
            return;
        }

        var current = SelectedItem is null ? -1 : _visibleItems.ToList().IndexOf(SelectedItem);
        var next = (current + delta) % _visibleItems.Count;
        if (next < 0)
        {
            next += _visibleItems.Count;
        }

        SelectedItem = _visibleItems[next];
        if (SelectedItem is { IsChrome: false })
        {
            IsOtherExpanded = true;
        }
    }

    internal void ToggleOtherExpanded() => IsOtherExpanded = !IsOtherExpanded;

    internal Task SelectNumberAsync(int number, bool incognito)
    {
        return number < 1 || number > _visibleItems.Count
            ? Task.CompletedTask
            : SelectItemAsync(_visibleItems[number - 1], incognito);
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

    internal async Task SelectItemAsync(TargetItemViewModel item, bool incognito)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (incognito && !item.IsChrome)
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
                !incognito && RememberHost && CanRememberHost,
                incognito ? LaunchMode.Incognito : LaunchMode.Normal,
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

        var result = _clipboardService.Copy(Session.Url.OriginalText);
        if (result.IsSuccess)
        {
            Complete(rulesChanged: false);
            return;
        }

        _dialogService.Error(result.Error!.UserMessage);
        ResetToSelecting();
    }

    internal void Cancel()
    {
        if (Interlocked.CompareExchange(
                ref _state,
                (int)PickerState.Cancelled,
                (int)PickerState.Selecting) != (int)PickerState.Selecting)
        {
            return;
        }

        NotifyState();
        Finished?.Invoke(this, new PickerFinishedEventArgs(rulesChanged: false));
    }

    internal void ClearResources()
    {
        foreach (var item in _visibleItems)
        {
            item.Image = null;
        }

        ChromeItems.Clear();
        OtherItems.Clear();
        SelectedItem = null;
        Finished = null;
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
    }

    private static bool IsRuleSaveFailure(string code)
    {
        return code.StartsWith("JSON_", StringComparison.Ordinal) ||
               code.StartsWith("LOCK_", StringComparison.Ordinal) ||
               code.StartsWith("CONFIG_", StringComparison.Ordinal) ||
               code is "URL_HOST" or "RULE_TARGET" or "RULE_INVALID";
    }

    private static string ShortenUrl(string original)
    {
        const int maximum = 180;
        return original.Length <= maximum
            ? original
            : original[..110] + "…" + original[^60..];
    }
}

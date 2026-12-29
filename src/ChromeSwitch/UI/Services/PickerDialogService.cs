using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.Imaging;
using ChromeSwitch.UI.ViewModels;
using ChromeSwitch.UI.Views;
using System.Windows;

namespace ChromeSwitch.UI.Services;

internal sealed class PickerDialogService : IPickerDialogService
{
    private readonly ILinkHandlingService _linkHandlingService;
    private readonly IClipboardService _clipboardService;
    private readonly IUserDialogService _dialogService;
    private readonly DualController? _dual;
    private readonly IIconExtractor _iconExtractor;

    internal PickerDialogService(
        ILinkHandlingService linkHandlingService,
        IClipboardService clipboardService,
        IUserDialogService dialogService,
        IIconExtractor iconExtractor, DualController? dual = null)
    {
        _dual = dual;
        _linkHandlingService = linkHandlingService ??
            throw new ArgumentNullException(nameof(linkHandlingService));
        _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _iconExtractor = iconExtractor ?? throw new ArgumentNullException(nameof(iconExtractor));
    }

    public async Task<PickerExit> ShowAsync(StartupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Kind != StartupPlanKind.ShowPicker || plan.Session is null || plan.Catalog is null)
        {
            throw new ArgumentException("启动计划不是有效选号会话。", nameof(plan));
        }

        var viewModel = new PickerViewModel(
            plan.Session,
            plan.Catalog,
            plan.CanRememberHost,
            plan.Warnings,
            _linkHandlingService,
            _clipboardService,
            _dialogService, _dual);
        var isDark = Styles.ThemeManager.IsDarkTheme;
        foreach (var item in viewModel.ChromeItems.Concat(viewModel.OtherItems))
        {
            item.Image = FallbackBadgeFactory.Create(
                item.Id,
                item.DisplayName,
                size: 64,
                dpiScale: 1.0,
                preferredArgb: item.HighlightColorArgb,
                isDarkTheme: isDark);
        }

        var window = new PickerWindow(viewModel, _iconExtractor);
        var owner = plan.Session.Origin == PickerOrigin.ManagementPreview
            ? Application.Current.MainWindow
            : null;
        var closed = new TaskCompletionSource<PickerExit>(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.Finished += (_, _) => window.RequestClose();
        window.Closed += (_, _) => closed.TrySetResult(viewModel.Exit);
        owner?.Hide();
        try
        {
            window.Show();
            return await closed.Task.ConfigureAwait(true);
        }
        finally
        {
            owner?.Show();
            owner?.Activate();
        }
    }
}

using ChromeSwitch.UI.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ChromeSwitch.SystemLayer.Icons;
using ChromeSwitch.UI.Imaging;
using ChromeSwitch.UI.ViewModels;
using Microsoft.Win32;

namespace ChromeSwitch.UI.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly DualController? _dual;
    private readonly AvatarImageLoader _avatarLoader = new();
    private readonly NativeIconExtractor _iconExtractor = new();
    private Point _dragStartPoint;
    private CatalogItemViewModel? _draggedChromeItem;
    private CatalogItemViewModel? _draggedOtherItem;

    internal MainWindow(MainViewModel viewModel, DualController? dual = null)
    {
        _dual = dual;
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        InitializeUpdates();
        GlassLayer.Background = Styles.FrostedNoise.Brush;
        Interop.AcrylicBackdrop.Apply(this, Styles.ThemeManager.IsDarkTheme);
        DataContext = viewModel;
        if (dual != null) DualHost.Content = new DualPanel(dual, viewModel.ChromeItems);
        ThemeButtonText.Text = Styles.ThemeManager.ModeDisplayText;
        StateChanged += (_, _) => UpdateWindowChromeState();
        Loaded += async (_, _) =>
        {
            UpdateWindowChromeState();
            Placement.PerMonitorWindowPlacer.PlaceOnCurrentMonitor(this);
            await LoadCatalogImagesAsync();
        };
        DpiChanged += (_, _) => Placement.PerMonitorWindowPlacer.PlaceOnCurrentMonitor(this);
    }

    private void UpdateWindowChromeState()
    {
        var isMaximized = WindowState == WindowState.Maximized;
        // WindowChrome 最大化时窗口会向屏幕外扩出缩放边框，留出安全边距避免内容贴边裁切。
        RootFrame.Margin = isMaximized ? new Thickness(7) : new Thickness(0);
        MaximizeRestoreButton.ToolTip = isMaximized ? "还原" : "最大化";
        MaximizeRestoreGlyph.Data = (Geometry)FindResource(isMaximized ? "IconRestore" : "IconMaximize");
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeRestore_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void CycleTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !button.IsEnabled)
        {
            return;
        }

        button.IsEnabled = false;
        try
        {
            Styles.ThemeManager.CycleTheme();
            ThemeButtonText.Text = Styles.ThemeManager.ModeDisplayText;
            await _viewModel.PersistThemeAsync(Styles.ThemeManager.ModeConfigValue);
            await LoadCatalogImagesAsync();
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private async void StripTracking_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox checkBox)
        {
            await _viewModel.SaveStripTrackingAsync(checkBox.IsChecked == true);
            if (_dual != null) _dual.StripTracking = _viewModel.StripTrackingParameters;
        }
    }

    private async void AutoSave_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox checkBox)
        {
            await _viewModel.SaveAutoSaveAsync(checkBox.IsChecked == true);
        }
    }

    private async void ChromeUp_Click(object sender, RoutedEventArgs e)
    {
        MoveChrome(sender, -1);
        if (_viewModel.AutoSavePreferences)
        {
            await _viewModel.SaveChromeAsync();
        }
    }

    private async void ChromeDown_Click(object sender, RoutedEventArgs e)
    {
        MoveChrome(sender, 1);
        if (_viewModel.AutoSavePreferences)
        {
            await _viewModel.SaveChromeAsync();
        }
    }

    private async void OtherUp_Click(object sender, RoutedEventArgs e)
    {
        MoveOther(sender, -1);
        if (_viewModel.AutoSavePreferences)
        {
            await _viewModel.SaveOtherAsync();
        }
    }

    private async void OtherDown_Click(object sender, RoutedEventArgs e)
    {
        MoveOther(sender, 1);
        if (_viewModel.AutoSavePreferences)
        {
            await _viewModel.SaveOtherAsync();
        }
    }

    private void ChromeCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Button or CheckBox)
        {
            return;
        }

        _dragStartPoint = e.GetPosition(null);
        _draggedChromeItem = (sender as FrameworkElement)?.DataContext as CatalogItemViewModel;
    }

    private void ChromeCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggedChromeItem is null)
        {
            return;
        }

        var diff = _dragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            DragDrop.DoDragDrop((DependencyObject)sender, _draggedChromeItem, DragDropEffects.Move);
            _draggedChromeItem = null;
        }
    }

    private async void ChromeCard_Drop(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CatalogItemViewModel target } &&
            e.Data.GetData(typeof(CatalogItemViewModel)) is CatalogItemViewModel source &&
            source != target &&
            _viewModel.ChromeItems.Contains(source))
        {
            _viewModel.ReorderChrome(source, target);
            if (_viewModel.AutoSavePreferences)
            {
                await _viewModel.SaveChromeAsync();
            }
        }
    }

    private void OtherCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Button or CheckBox)
        {
            return;
        }

        _dragStartPoint = e.GetPosition(null);
        _draggedOtherItem = (sender as FrameworkElement)?.DataContext as CatalogItemViewModel;
    }

    private void OtherCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggedOtherItem is null)
        {
            return;
        }

        var diff = _dragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            DragDrop.DoDragDrop((DependencyObject)sender, _draggedOtherItem, DragDropEffects.Move);
            _draggedOtherItem = null;
        }
    }

    private async void OtherCard_Drop(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CatalogItemViewModel target } &&
            e.Data.GetData(typeof(CatalogItemViewModel)) is CatalogItemViewModel source &&
            source != target &&
            _viewModel.OtherItems.Contains(source))
        {
            _viewModel.ReorderOther(source, target);
            if (_viewModel.AutoSavePreferences)
            {
                await _viewModel.SaveOtherAsync();
            }
        }
    }

    private void MoveChrome(object sender, int delta)
    {
        if (sender is FrameworkElement { DataContext: CatalogItemViewModel item })
        {
            _viewModel.MoveChrome(item, delta);
        }
    }

    private void MoveOther(object sender, int delta)
    {
        if (sender is FrameworkElement { DataContext: CatalogItemViewModel item })
        {
            _viewModel.MoveOther(item, delta);
        }
    }

    private async void ChromeHidden_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: CatalogItemViewModel item } checkBox)
        {
            _viewModel.SetChromeHidden(item, checkBox.IsChecked == true);
            if (_viewModel.AutoSavePreferences)
            {
                await _viewModel.SaveChromeAsync();
            }
        }
    }

    private async void OtherHidden_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: CatalogItemViewModel item } checkBox)
        {
            _viewModel.SetOtherHidden(item, checkBox.IsChecked == true);
            if (_viewModel.AutoSavePreferences)
            {
                await _viewModel.SaveOtherAsync();
            }
        }
    }

    private async void SaveChrome_Click(object sender, RoutedEventArgs e) => await _viewModel.SaveChromeAsync();

    private async void SaveOther_Click(object sender, RoutedEventArgs e) => await _viewModel.SaveOtherAsync();

    private void NewRule_Click(object sender, RoutedEventArgs e) => _viewModel.NewRule();

    private async void SaveRule_Click(object sender, RoutedEventArgs e) => await _viewModel.SaveRuleAsync();

    private async void DeleteRule_Click(object sender, RoutedEventArgs e) => await _viewModel.DeleteRuleAsync();

    private async void ImportRules_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入 ChromeSwitch 分流规则备份",
            Filter = "JSON 文件 (*.json)|*.json|所有文件 (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) == true)
        {
            await _viewModel.ImportRulesAsync(dialog.FileName);
        }
    }

    private async void ExportRules_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出 ChromeSwitch 分流规则备份",
            Filter = "JSON 文件 (*.json)|*.json",
            FileName = "chromeswitch-rules-backup.json",
        };
        if (dialog.ShowDialog(this) == true)
        {
            await _viewModel.ExportRulesAsync(dialog.FileName);
        }
    }

    private async void AddSourceApp_Click(object sender, RoutedEventArgs e) => await _viewModel.AddSourceAppRuleAsync();

    private async void DeleteSourceApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SourceAppRuleItemViewModel item })
        {
            await _viewModel.RemoveSourceAppRuleAsync(item);
        }
    }

    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.PreviewAsync(_dual == null ? null : _dual.ConfirmRedirect);
        await LoadCatalogImagesAsync();
    }

    private void Register_Click(object sender, RoutedEventArgs e) => _viewModel.Register();

    private void ToggleProtocol_Click(object sender, RoutedEventArgs e) => _viewModel.ToggleProtocolRegistration();

    private void Settings_Click(object sender, RoutedEventArgs e) => _viewModel.OpenSettings();

    private void Cleanup_Click(object sender, RoutedEventArgs e) => _viewModel.Cleanup();

    private async Task LoadCatalogImagesAsync()
    {
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var isDark = Styles.ThemeManager.IsDarkTheme;
        foreach (var item in _viewModel.ChromeItems.ToArray())
        {
            item.Image = FallbackBadgeFactory.Create(
                item.Id,
                item.DisplayName,
                size: 64,
                dpiScale: dpi,
                preferredArgb: item.HighlightColorArgb,
                isDarkTheme: isDark);
            var loaded = await _avatarLoader.LoadAsync(item.AvatarFilePath, dpi);
            if (loaded is not null)
            {
                item.Image = loaded;
            }
        }

        foreach (var item in _viewModel.OtherItems.ToArray())
        {
            ImageSource? loaded = null;
            if (!string.IsNullOrWhiteSpace(item.AvatarFilePath))
            {
                loaded = await _avatarLoader.LoadAsync(item.AvatarFilePath, dpi);
            }

            if (loaded is null && item.IconExecutablePath is not null)
            {
                loaded = await Task.Run(() =>
                    IconImageLoader.Load(_iconExtractor, item.IconExecutablePath, (int)Math.Ceiling(32 * dpi)));
            }

            item.Image = loaded ?? FallbackBadgeFactory.Create(
                item.Id,
                item.DisplayName,
                size: 48,
                dpiScale: dpi,
                preferredArgb: item.HighlightColorArgb,
                isDarkTheme: isDark);
        }
    }
}

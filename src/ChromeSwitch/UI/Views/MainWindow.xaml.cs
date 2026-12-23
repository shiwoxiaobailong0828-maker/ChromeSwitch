using System.Windows;
using System.Windows.Controls;
using ChromeSwitch.UI.ViewModels;

namespace ChromeSwitch.UI.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    internal MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = viewModel;
        ThemeButtonText.Text = Styles.ThemeManager.ModeDisplayText;
        SourceInitialized += (_, _) => Styles.ThemeManager.ApplyWindowChromeAttributes(this);
        Loaded += (_, _) => Placement.PerMonitorWindowPlacer.PlaceOnCurrentMonitor(this);
        DpiChanged += (_, _) => Placement.PerMonitorWindowPlacer.PlaceOnCurrentMonitor(this);
    }

    private void CycleTheme_Click(object sender, RoutedEventArgs e)
    {
        Styles.ThemeManager.CycleTheme();
        ThemeButtonText.Text = Styles.ThemeManager.ModeDisplayText;
    }

    private void ChromeUp_Click(object sender, RoutedEventArgs e) => MoveChrome(sender, -1);

    private void ChromeDown_Click(object sender, RoutedEventArgs e) => MoveChrome(sender, 1);

    private void OtherUp_Click(object sender, RoutedEventArgs e) => MoveOther(sender, -1);

    private void OtherDown_Click(object sender, RoutedEventArgs e) => MoveOther(sender, 1);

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

    private void ChromeHidden_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: CatalogItemViewModel item })
        {
            _viewModel.SetChromeHidden(item, item.IsHidden);
        }
    }

    private void OtherHidden_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: CatalogItemViewModel item })
        {
            _viewModel.SetOtherHidden(item, item.IsHidden);
        }
    }

    private async void SaveChrome_Click(object sender, RoutedEventArgs e) => await _viewModel.SaveChromeAsync();

    private async void SaveOther_Click(object sender, RoutedEventArgs e) => await _viewModel.SaveOtherAsync();

    private void NewRule_Click(object sender, RoutedEventArgs e) => _viewModel.NewRule();

    private async void SaveRule_Click(object sender, RoutedEventArgs e) => await _viewModel.SaveRuleAsync();

    private async void DeleteRule_Click(object sender, RoutedEventArgs e) => await _viewModel.DeleteRuleAsync();

    private async void Preview_Click(object sender, RoutedEventArgs e) => await _viewModel.PreviewAsync();

    private void Register_Click(object sender, RoutedEventArgs e) => _viewModel.Register();

    private void Settings_Click(object sender, RoutedEventArgs e) => _viewModel.OpenSettings();

    private void Cleanup_Click(object sender, RoutedEventArgs e) => _viewModel.Cleanup();
}

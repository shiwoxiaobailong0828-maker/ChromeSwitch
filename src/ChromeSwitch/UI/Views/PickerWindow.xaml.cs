using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.UI.Imaging;
using ChromeSwitch.UI.Input;
using ChromeSwitch.UI.Placement;
using ChromeSwitch.UI.ViewModels;

namespace ChromeSwitch.UI.Views;

public partial class PickerWindow : Window
{
    private readonly PickerViewModel _viewModel;
    private readonly IIconExtractor _iconExtractor;
    private readonly AvatarImageLoader _avatarLoader = new();
    private readonly PickerActivationController _activation = new();
    private bool _isClosing;
    private bool _resourcesReleased;
    private IntPtr _currentMonitor;

    internal PickerWindow(PickerViewModel viewModel, IIconExtractor iconExtractor)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _iconExtractor = iconExtractor ?? throw new ArgumentNullException(nameof(iconExtractor));
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += (_, _) => Styles.ThemeManager.ApplyWindowChromeAttributes(this);
        Loaded += OnLoaded;
        Activated += OnActivated;
        Deactivated += OnDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
        Closed += OnClosed;
        DpiChanged += (_, _) =>
        {
            ResizeAndClampToMonitor();
            _currentMonitor = PerMonitorWindowPlacer.GetCurrentMonitor(this);
        };
        LocationChanged += (_, _) => RecheckMonitor();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        PerMonitorWindowPlacer.Place(this);
        _currentMonitor = PerMonitorWindowPlacer.GetCurrentMonitor(this);
        Activate();
        Focus();
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
        FocusSelectedTarget();
        await LoadImagesAsync();
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        _activation.Activated();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Topmost = false);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusSelectedTarget);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        _activation.Deactivated(_viewModel.State, _viewModel.Cancel);
    }

    private void RecheckMonitor()
    {
        if (_resourcesReleased)
        {
            return;
        }

        var monitor = PerMonitorWindowPlacer.GetCurrentMonitor(this);
        if (monitor == IntPtr.Zero || monitor == _currentMonitor)
        {
            return;
        }

        _currentMonitor = monitor;
        PerMonitorWindowPlacer.PlaceOnCurrentMonitor(this);
    }

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsActive || _viewModel.State != PickerState.Selecting)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var action = PickerInputController.Resolve(
            e.Key,
            modifiers.HasFlag(ModifierKeys.Control),
            modifiers.HasFlag(ModifierKeys.Shift));
        switch (action.Kind)
        {
            case PickerInputKind.None:
                return;
            case PickerInputKind.Number:
                await _viewModel.SelectNumberAsync(action.Number, action.Incognito);
                break;
            case PickerInputKind.MoveNext:
                var expandedBeforeNext = _viewModel.IsOtherExpanded;
                _viewModel.MoveSelection(1);
                if (_viewModel.IsOtherExpanded != expandedBeforeNext)
                {
                    ResizeAndClampToMonitor();
                }

                FocusSelectedTarget();
                break;
            case PickerInputKind.MovePrevious:
                var expandedBeforePrev = _viewModel.IsOtherExpanded;
                _viewModel.MoveSelection(-1);
                if (_viewModel.IsOtherExpanded != expandedBeforePrev)
                {
                    ResizeAndClampToMonitor();
                }

                FocusSelectedTarget();
                break;
            case PickerInputKind.Accept:
                await _viewModel.OpenSelectedAsync();
                break;
            case PickerInputKind.Cancel:
                _viewModel.Cancel();
                break;
        }

        e.Handled = true;
    }

    private async void Target_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TargetItemViewModel item })
        {
            await _viewModel.SelectItemAsync(
                item,
                Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        }
    }

    private async void Incognito_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.OpenIncognitoAsync();
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.CopyAsync();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _viewModel.Cancel();

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private void ToggleOther_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ToggleOtherExpanded();
        ResizeAndClampToMonitor();
    }

    private void ResizeAndClampToMonitor()
    {
        SizeToContent = SizeToContent.Height;
        UpdateLayout();
        PerMonitorWindowPlacer.PlaceOnCurrentMonitor(this);
    }

    internal void RequestClose()
    {
        if (!_isClosing && !_resourcesReleased)
        {
            Close();
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_viewModel.State == PickerState.Submitting)
        {
            e.Cancel = true;
            return;
        }

        _isClosing = true;
        if (_viewModel.State == PickerState.Selecting)
        {
            _viewModel.Cancel();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _resourcesReleased = true;
        _viewModel.ClearResources();
        DataContext = null;
    }

    private async Task LoadImagesAsync()
    {
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var chromeItems = _viewModel.ChromeItems.ToArray();
        var otherItems = _viewModel.OtherItems.ToArray();
        foreach (var item in chromeItems)
        {
            var loaded = await _avatarLoader.LoadAsync(item.AvatarFilePath, dpi);
            if (!_resourcesReleased && loaded is not null)
            {
                item.Image = loaded;
            }

            if (_resourcesReleased)
            {
                return;
            }
        }

        foreach (var item in otherItems)
        {
            if (item.IconExecutablePath is null)
            {
                continue;
            }

            var loaded = await Task.Run(() =>
                IconImageLoader.Load(_iconExtractor, item.IconExecutablePath, 32));
            if (!_resourcesReleased && loaded is not null)
            {
                item.Image = loaded;
            }

            if (_resourcesReleased)
            {
                return;
            }
        }
    }

    private void FocusSelectedTarget()
    {
        var selected = _viewModel.SelectedItem;
        if (selected is null)
        {
            Focus();
            return;
        }

        var itemsControl = selected.IsChrome ? ChromeItemsControl : OtherItemsControl;
        var container = itemsControl.ItemContainerGenerator.ContainerFromItem(selected);
        var button = container is null ? null : FindVisualChild<Button>(container);
        if (button is not null)
        {
            Keyboard.Focus(button);
        }
        else
        {
            Focus();
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);
}

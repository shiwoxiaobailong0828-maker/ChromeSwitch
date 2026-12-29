using System.Windows.Controls;
using System.Windows.Data;
using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.Services;
using ChromeSwitch.UI.ViewModels;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

[Collection("WPF application")]
public sealed class BindingContractTests
{
    [Fact]
    public void 普通绑定可以读取内部类的公开主机属性()
    {
        StaTestRunner.Run(() =>
        {
        var links = new FakeLinkHandlingService();
        var url = new ChromeSwitch.Core.Services.UrlValidator(
            new ChromeSwitch.Core.Services.HostNameNormalizer()).Validate("https://example.com/a");
        var viewModel = new PickerViewModel(
            PickerSession.Create(url.Value!, PickerOrigin.ExternalUrl, false),
            new CatalogSnapshot([], [], [], [], []),
            true,
            [],
            links,
            new FakeClipboardService(),
            new FakeUserDialogService());
        var target = new TextBlock { DataContext = viewModel };

        BindingOperations.SetBinding(target, TextBlock.TextProperty, new Binding("Host"));
        BindingOperations.GetBindingExpression(target, TextBlock.TextProperty)!.UpdateTarget();

        Assert.Equal("example.com", target.Text);
        if (System.Windows.Application.Current is null) { _ = new ChromeSwitch.App(); }
        var window = new ChromeSwitch.UI.Views.PickerWindow(viewModel, new ChromeSwitch.SystemLayer.Icons.NativeIconExtractor());
        Assert.NotNull(window);
        });
    }

    [Fact]
    public void 标题栏关闭触发OnClosing取消时不会重入Close崩溃()
    {
        StaTestRunner.Run(() =>
        {
            if (System.Windows.Application.Current is null) { _ = new ChromeSwitch.App(); }
            var links = new FakeLinkHandlingService();
            var url = new ChromeSwitch.Core.Services.UrlValidator(
                new ChromeSwitch.Core.Services.HostNameNormalizer()).Validate("https://example.com/close");
            var viewModel = new PickerViewModel(
                PickerSession.Create(url.Value!, PickerOrigin.ExternalUrl, false),
                new CatalogSnapshot([], [], [], [], []),
                true,
                [],
                links,
                new FakeClipboardService(),
                new FakeUserDialogService());
            var window = new ChromeSwitch.UI.Views.PickerWindow(
                viewModel,
                new ChromeSwitch.SystemLayer.Icons.NativeIconExtractor());
            viewModel.Finished += (_, _) => window.RequestClose();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            Assert.NotEqual(IntPtr.Zero, hwnd);

            window.Close();

            Assert.Equal(PickerState.Cancelled, viewModel.State);
            Assert.Empty(links.Calls);
        });
    }

    [Fact]
    public void 深浅双主题切换可正常构建并布局选号与管理窗口()
    {
        StaTestRunner.Run(() =>
        {
            if (System.Windows.Application.Current is null) { _ = new ChromeSwitch.App(); }
            var url = new ChromeSwitch.Core.Services.UrlValidator(
                new ChromeSwitch.Core.Services.HostNameNormalizer()).Validate("https://a-long-subdomain-for-header-layout.example.com/openai");
            var catalog = new CatalogSnapshot(
                [new ChromeProfile("Default", "主力账号", "work@example.com", null)],
                [new OtherBrowser("Edge", "Microsoft Edge", @"C:\Edge\msedge.exe")],
                [new ChromeProfile("Default", "主力账号", "work@example.com", null)],
                [new OtherBrowser("Edge", "Microsoft Edge", @"C:\Edge\msedge.exe")],
                [new OpenTarget(OpenTargetKind.ChromeProfile, "Default")]);

            ChromeSwitch.UI.Styles.ThemeManager.ApplyFromConfig(null);
            Assert.False(ChromeSwitch.UI.Styles.ThemeManager.IsDarkTheme);
            foreach (var mode in new[]
                     {
                         ChromeSwitch.UI.Styles.AppThemeMode.Dark,
                         ChromeSwitch.UI.Styles.AppThemeMode.Light,
                     })
            {
                ChromeSwitch.UI.Styles.ThemeManager.Apply(mode);
                var pickerVm = new PickerViewModel(
                    PickerSession.Create(url.Value!, PickerOrigin.ExternalUrl, false),
                    catalog,
                    true,
                    [],
                    new FakeLinkHandlingService(),
                    new FakeClipboardService(),
                    new FakeUserDialogService());
                var picker = new ChromeSwitch.UI.Views.PickerWindow(
                    pickerVm,
                    new ChromeSwitch.SystemLayer.Icons.NativeIconExtractor());
                var pickerRoot = (System.Windows.FrameworkElement)picker.Content;
                pickerRoot.Measure(new System.Windows.Size(376, 560));
                pickerRoot.Arrange(new System.Windows.Rect(0, 0, 376, pickerRoot.DesiredSize.Height));
                Assert.True(pickerRoot.DesiredSize.Height > 120);
                var settings = Assert.IsType<Button>(picker.FindName("ManagementButton"));
                Assert.True(settings.ActualWidth >= 30);
                var point = settings.TranslatePoint(new System.Windows.Point(), pickerRoot);
                Assert.InRange(point.X + settings.ActualWidth, 0, pickerRoot.ActualWidth);
                Assert.NotNull(picker.FindResource("GlassSkyBrush"));
                Assert.NotNull(picker.FindResource("GlassMintBrush"));
                settings.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(PickerExit.OpenManagement, pickerVm.Exit);

                var mainContext = new MainTestContext();
                var main = new ChromeSwitch.UI.Views.MainWindow(mainContext.ViewModel);
                var mainRoot = (System.Windows.FrameworkElement)main.Content;
                mainRoot.Measure(new System.Windows.Size(1020, 750));
                mainRoot.Arrange(new System.Windows.Rect(0, 0, 1020, 750));
                Assert.True(mainRoot.RenderSize.Width >= 900);
            }
        });
    }

    [Fact]
    public void 管理TestUrl双向绑定能写回ViewModel()
    {
        StaTestRunner.Run(() =>
        {
        var context = new MainTestContext();
        var input = new TextBox { DataContext = context.ViewModel };
        BindingOperations.SetBinding(input, TextBox.TextProperty, new Binding("TestUrl")
        {
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });

        input.Text = "https://example.com/updated";
        BindingOperations.GetBindingExpression(input, TextBox.TextProperty)!.UpdateSource();

        Assert.Equal("https://example.com/updated", context.ViewModel.TestUrl);
        });
    }
}

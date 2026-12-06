using System.Windows.Controls;
using System.Windows.Data;
using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.ViewModels;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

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

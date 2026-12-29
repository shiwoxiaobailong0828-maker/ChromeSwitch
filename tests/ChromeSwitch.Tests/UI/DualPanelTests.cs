using System.IO;
using System.Windows;
using System.Windows.Controls;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Processes;
using ChromeSwitch.SystemLayer.Registration;
using ChromeSwitch.Tests.Core;
using ChromeSwitch.UI.Services;
using ChromeSwitch.UI.ViewModels;
using ChromeSwitch.UI.Views;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

[Collection("WPF application")]
public sealed class DualPanelTests
{
    [Fact]
    public void CompactTilesUseSeparateColumnsAndReturnToFullList()
    {
        StaTestRunner.Run(() =>
        {
            if (Application.Current == null) _ = new ChromeSwitch.App();
            var url = new UrlValidator(new HostNameNormalizer()).Validate("https://example.org");
            var profiles = new[] { "Default", "Profile 1", "Profile 2" }
                .Select(id => new ChromeProfile(id, id, "test@example.org", null)).ToArray();
            var vm = new PickerViewModel(PickerSession.Create(url.Value!,PickerOrigin.ExternalUrl,false),
                new CatalogSnapshot(profiles, [], profiles, [], []),true,[],
                new FakeLinkHandlingService(), new FakeClipboardService(), new FakeUserDialogService(),
                settings: new DualSettings { A = "Profile 2", B = "Default", Keys = "QWBDCIR" });
            var window = new PickerWindow(vm,new ChromeSwitch.SystemLayer.Icons.NativeIconExtractor());
            var root = (FrameworkElement)window.Content;
            void Arrange()
            {
                root.Measure(new Size(436,660));
                root.Arrange(new Rect(0,0,436,root.DesiredSize.Height));
                root.UpdateLayout();
            }
            Arrange();
            var items = window.ChromeItemsControl;
            Assert.Equal(2, items.Items.Count);
            Assert.Equal("Q", vm.DisplayedChromeItems[0].Shortcut);
            var left = (FrameworkElement)items.ItemContainerGenerator.ContainerFromIndex(0);
            var right = (FrameworkElement)items.ItemContainerGenerator.ContainerFromIndex(1);
            Assert.True(right.TranslatePoint(new Point(),root).X > left.TranslatePoint(new Point(),root).X);
            vm.ToggleOtherExpanded();
            Arrange();
            Assert.Equal(3, items.Items.Count);
            Assert.False(vm.UseTiles);
            vm.ToggleOtherExpanded();
            Assert.True(vm.UseTiles);
            window.Close();
        });
    }

    [Fact]
    public void NewPanelLoadsWithSavedPairAndFavorite()
    {
        StaTestRunner.Run(() =>
        {
            if (Application.Current == null) _ = new ChromeSwitch.App();
            using var directory = new DualTestDirectory();
            var controller = new DualController(new JsonConfigRepository(
                Path.Combine(directory.FullName,"config.json"),new HostNameNormalizer()),
                new FakeTargetResolver(),new BrowserLauncher(),new WindowsRegistrationService(),
                global::System.Windows.Threading.Dispatcher.CurrentDispatcher);
            controller.Apply(AppConfig.Empty with {Dual = new DualSettings
            {
                A = "Default", B = "Profile 1", Favorites = [new Favorite("测试","https://example.org/")]
            }});
            var panel = new DualPanel(controller,new[] { "Default","Profile 1" }.Select(id =>
                new CatalogItemViewModel(new OpenTarget(OpenTargetKind.ChromeProfile,id),id,null,false)));
            panel.Editor.Visibility = Visibility.Visible;
            panel.Measure(new Size(920, 900));
            panel.Arrange(new Rect(0,0,920,900));
            Assert.Equal("Default",panel.First.SelectedValue);
            Assert.Equal("Profile 1",panel.Second.SelectedValue);
            Assert.Single(panel.Sites.Items);
            Assert.Equal(7, panel.KeyRow.Children.OfType<TextBox>().Count());
        });
    }
}

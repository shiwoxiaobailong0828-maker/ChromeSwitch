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

public sealed class DualPanelTests
{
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

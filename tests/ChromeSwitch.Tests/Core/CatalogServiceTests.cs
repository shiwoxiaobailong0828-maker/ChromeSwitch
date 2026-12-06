using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class CatalogServiceTests
{
    [Fact]
    public void 排序隐藏新项和过期项遵循统一编号()
    {
        var service = CreateService(out _, out _, out _);
        var chrome = new[]
        {
            Profile("Default", "Zebra"),
            Profile("Profile 1", "Beta"),
            Profile("Profile 2", "Alpha"),
        };
        var browsers = new[]
        {
            Browser("MSEdge", "Edge"),
            Browser("Firefox", "Firefox"),
        };
        var config = new AppConfig(
            new ChromeDisplayPreferences(
                ["Profile 1", "Removed Profile"],
                ["Profile 2", "Removed Hidden"]),
            new OtherBrowserDisplayPreferences(["Firefox", "Removed Browser"], ["Firefox"]));

        var snapshot = service.Arrange(chrome, browsers, config);

        Assert.Equal(
            ["Profile 1", "Profile 2", "Default"],
            snapshot.ChromeProfiles.Select(profile => profile.ProfileId));
        Assert.Equal(
            ["Profile 1", "Default"],
            snapshot.VisibleChromeProfiles.Select(profile => profile.ProfileId));
        Assert.Equal(["Firefox", "MSEdge"], snapshot.OtherBrowsers.Select(browser => browser.RegistrationId));
        Assert.Equal(["MSEdge"], snapshot.VisibleOtherBrowsers.Select(browser => browser.RegistrationId));
        Assert.Equal(
            [
                new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1"),
                new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
                new OpenTarget(OpenTargetKind.OtherBrowser, "MSEdge"),
            ],
            snapshot.VisibleTargets);
        Assert.DoesNotContain(snapshot.ChromeProfiles, profile => profile.ProfileId == "Removed Profile");
    }

    [Fact]
    public void 全部隐藏或目录为空时明确没有可见目标()
    {
        var service = CreateService(out _, out _, out _);
        var config = new AppConfig(
            new ChromeDisplayPreferences([], ["Default"]),
            OtherBrowserDisplayPreferences.Empty);

        var snapshot = service.Arrange([Profile("Default", "大号")], [], config);

        Assert.Single(snapshot.ChromeProfiles);
        Assert.Empty(snapshot.VisibleTargets);
        Assert.False(snapshot.HasVisibleTargets);
        Assert.False(CatalogSnapshot.Empty.HasVisibleTargets);
    }

    [Fact]
    public async Task Chrome失败时其他浏览器仍可部分成功()
    {
        var service = CreateService(out var locator, out var reader, out var discovery);
        locator.Result = OperationResult<ChromeInstallation>.Failure(
            new UserError("CHROME_NOT_FOUND", "未找到 Chrome。"));
        discovery.Result = CatalogReadResult<OtherBrowser>.Success(
            [Browser("Firefox", "Firefox")]);

        var result = await service.LoadAsync(AppConfig.Empty, CancellationToken.None);

        Assert.Equal(1, locator.Calls);
        Assert.Equal(0, reader.Calls);
        Assert.Equal(1, discovery.Calls);
        Assert.Empty(result.Catalog.VisibleChromeProfiles);
        Assert.Single(result.Catalog.VisibleOtherBrowsers);
        Assert.Contains(result.Warnings, warning => warning.Code == "CHROME_NOT_FOUND");
    }

    private static CatalogService CreateService(
        out FakeChromeLocator locator,
        out FakeChromeProfileReader reader,
        out FakeOtherBrowserDiscovery discovery)
    {
        locator = new FakeChromeLocator();
        reader = new FakeChromeProfileReader();
        discovery = new FakeOtherBrowserDiscovery();
        return new CatalogService(locator, reader, discovery);
    }

    private static ChromeProfile Profile(string id, string name)
    {
        return new ChromeProfile(id, name, null, null);
    }

    private static OtherBrowser Browser(string id, string name)
    {
        return new OtherBrowser(id, name, $@"C:\Browsers\{id}.exe");
    }
}

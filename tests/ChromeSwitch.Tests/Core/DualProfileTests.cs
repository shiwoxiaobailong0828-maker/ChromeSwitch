using System.IO;
using System.Text.Json;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.SystemLayer.Companion;
using ChromeSwitch.Tests.SystemLayerTests;
using ChromeSwitch.Tests.Ui;
using ChromeSwitch.UI.Input;
using ChromeSwitch.UI.ViewModels;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class DualProfileTests
{
    private static readonly DualSettings Pair = new() { A = "Default", B = "Profile 2" };
    private static ValidatedUrl Url(string text) => new UrlValidator(new HostNameNormalizer()).Validate(text).Value!;

    [Theory]
    [InlineData("https://link.zhihu.com/?target=https%3A%2F%2Fa.example%2F%3Ft%3D%252F%23x", "https://a.example/?t=%2F#x")]
    [InlineData("https://link.juejin.cn/?target=https://a.example/", "https://a.example/")]
    [InlineData("https://link.zhihu.com.evil.example/?target=https://a.example/", null)]
    [InlineData("https://link.zhihu.com/other?target=https://a.example/", null)]
    [InlineData("https://link.zhihu.com/?target=file:///test", null)]
    [InlineData("https://link.zhihu.com/?target=https://alice@a.example/", null)]
    [InlineData("https://link.zhihu.com/?target=https://a.example/&target=https://b.example/", null)]
    [InlineData("https://link.zhihu.com/?target=javascript:alert(1)", null)]
    public void RedirectsRequireKnownRoutesAndUnambiguousWebTargets(string raw, string? expected) =>
        Assert.Equal(expected, RedirectLink.Extract(Url(raw))?.OriginalText);

    [Fact]
    public async Task PreviewRoutesOnlyTheConfirmedLinkAndHonorsCancellation()
    {
        var context = new MainTestContext();
        context.ViewModel.TestUrl = "https://link.zhihu.com/?target=https%3A%2F%2Fexample.org%2F";
        await context.ViewModel.PreviewAsync(_ => null);
        Assert.Empty(context.Startup.Calls);
        await context.ViewModel.PreviewAsync(RedirectLink.Extract);
        Assert.Equal("https://example.org/", Assert.Single(context.Startup.Calls).Input.RawUrl);
        await context.ViewModel.PreviewAsync(url => url);
        Assert.Equal(context.ViewModel.TestUrl, context.Startup.Calls.Last().Input.RawUrl);
        Assert.Equal(StartupSource.ManagementPreview, context.Startup.Calls.Last().Input.Source);
    }

    [Fact]
    public async Task UpgradeFromLegacyConfigPersistsOrderedFavoritesWithoutModifyingRules()
    {
        using var directory = new DualTestDirectory();
        var file = Path.Combine(directory.FullName, "config.json");
        var rules = Path.Combine(directory.FullName, "rules.json");
        const string originalRules = """{"schemaVersion":1,"rules":[]}""";
        await File.WriteAllTextAsync(rules, originalRules);
        await File.WriteAllTextAsync(file, """
            {"schemaVersion":1,"theme":"dark","stripTrackingParameters":true,
             "chromeProfiles":{"order":["Profile 2","Default"],"hidden":["Profile 1"]}}
            """);
        JsonConfigRepository Restart() => new(file, new HostNameNormalizer());
        var legacy = await Restart().LoadAsync(default);
        Assert.Null(legacy.FatalError);
        Assert.False(legacy.Config.Dual.Paired);
        Assert.Empty(legacy.Config.Dual.Favorites);
        var first = new Favorite("搜索","https://search.example/");
        var second = new Favorite("邮箱","https://mail.example/");
        var settings = Pair with { Favorites=[first,second], Keys="QWBDCIR" };
        Assert.True((await Restart().SaveDualAsync(settings)).IsSuccess);
        var edited = settings with { Favorites=[second,first with {Name="常用搜索"}] };
        Assert.True((await Restart().SaveDualAsync(edited)).IsSuccess);
        var saved = (await Restart().LoadAsync(default)).Config;
        Assert.Equal(edited.Favorites,saved.Dual.Favorites);
        Assert.Equal("QWBDCIR",saved.Dual.Keys);
        Assert.Equal("dark",saved.Theme);
        Assert.True(saved.StripTrackingParameters);
        Assert.Equal(new[] {"Profile 2","Default"},saved.ChromeProfiles.Order);
        Assert.Equal("Profile 1",Assert.Single(saved.ChromeProfiles.Hidden));
        Assert.True((await Restart().SaveDualAsync(edited with {Favorites=[second]})).IsSuccess);
        Assert.Equal(second, Assert.Single((await Restart().LoadAsync(default)).Config.Dual.Favorites));
        Assert.Equal(originalRules,await File.ReadAllTextAsync(rules));
    }

    [Fact]
    public void SettingsRejectAmbiguityAndInvalidFavorites()
    {
        Assert.Null(Pair.Validate());
        Assert.NotNull((Pair with { B = "default" }).Validate());
        Assert.NotNull((Pair with { B = null }).Validate());
        Assert.NotNull((Pair with { Dwell = 0 }).Validate());
        Assert.NotNull((Pair with { Keys = "12BDCI1" }).Validate());
        Assert.NotNull((Pair with { Favorites = [new("local", "file:///c:")] }).Validate());
        Assert.Equal(-1, Pair.Slot("Profile 1"));
    }

    [Fact]
    public async Task SettingsSurviveIndependentPreferenceWritesAndPreserveForeignProperties()
    {
        using var directory = new DualTestDirectory();
        var file = Path.Combine(directory.FullName, "config.json");
        await File.WriteAllTextAsync(file, """{"schemaVersion":1,"dual":{"unknown":42},"untouched":true}""");
        var repo = new JsonConfigRepository(file, new HostNameNormalizer());
        var expected = Pair with { Favorites = [new("学习", "https://example.org/")], Duplicates = DuplicatePolicy.Focus };
        Assert.True((await repo.SaveDualAsync(expected)).IsSuccess);
        Assert.True((await repo.SaveThemeAsync("dark", default)).IsSuccess);
        var settings = (await repo.LoadAsync(default)).Config.Dual;
        Assert.Equal(expected.B, settings.B);
        Assert.Equal(expected.Favorites, settings.Favorites);
        Assert.Equal(DuplicatePolicy.Focus, settings.Duplicates);
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(file));
        Assert.Equal(42, json.RootElement.GetProperty("dual").GetProperty("unknown").GetInt32());
        Assert.True(json.RootElement.GetProperty("untouched").GetBoolean());
        await File.WriteAllTextAsync(file, """{"schemaVersion":1,"dual":{"a":"Default","b":"Default"}}""");
        Assert.False((await repo.SaveDualAsync(expected)).IsSuccess);
    }

    [Fact]
    public void StaleSlotNeverTargetsTheNextProfile()
    {
        var links = new FakeLinkHandlingService();
        var vm = Picker(links, "Profile 4", "Profile 2");
        Assert.Equal("Profile 2", Assert.Single(vm.DisplayedChromeItems).Id);
        Assert.Equal(2, vm.SelectedItem!.Number);
        Assert.True(vm.SelectNumberWithPrivateAsync(1,false).IsCompletedSuccessfully);
        Assert.Empty(links.Calls);
        vm.ToggleOtherExpanded();
        Assert.Equal(3, vm.DisplayedChromeItems.Last().Number);
        Assert.Equal(2, vm.DisplayedChromeItems.First().Number);
    }

    [Fact]
    public async Task PairOrderAndShortcutsSurviveSearchAndExpansion()
    {
        var links = new FakeLinkHandlingService();
        var vm = Picker(links,"Profile 1", "Profile 2", "Default");
        Assert.Equal(new[] {"Default","Profile 2"}, vm.DisplayedChromeItems.Select(x => x.Id));
        vm.OpenSearch();
        vm.SearchText = "Profile 1";
        Assert.Equal(3, Assert.Single(vm.DisplayedChromeItems).Number);
        vm.CloseSearch();
        Assert.True(vm.IsOtherExpanded);
        vm.ToggleOtherExpanded();
        Assert.Contains(vm.SelectedItem,vm.DisplayedChromeItems);
        await vm.SelectNumberWithPrivateAsync(2,true);
        var call = Assert.Single(links.Calls);
        Assert.Equal("Profile 2",call.Target.Id);
        Assert.Equal(LaunchMode.Incognito,call.Mode);
    }

    private static PickerViewModel Picker(FakeLinkHandlingService links, params string[] ids)
    {
        var items = ids.Select(x => new ChromeProfile(x, x, null, null)).ToArray();
        return new PickerViewModel(PickerSession.Create(Url("https://example.org"), PickerOrigin.ExternalUrl, false),
            new CatalogSnapshot(items,[],items,[],[]),true,[],links,new FakeClipboardService(),
            new FakeUserDialogService(),settings:Pair);
    }

    [Fact]
    public void GestureRequiresUninterruptedDwellAndRejectsDiagonalMotion()
    {
        var g = new SlideSelector(64,200);
        Assert.Equal(SlideChoice.None,g.Sample(-80,0,0));
        Assert.Equal(SlideChoice.None,g.Sample(0,0,190));
        Assert.Equal(SlideChoice.None,g.Sample(-80,0,210));
        Assert.Equal(SlideChoice.A,g.Sample(-80,0,410));
        Assert.Equal(SlideChoice.None,g.Sample(90,90,670));
        Assert.Equal(SlideChoice.None,g.Sample(70,0,680));
        Assert.Equal(SlideChoice.B,g.Sample(70,0,880));
        Assert.Equal(SlideChoice.None,g.Sample(0,85,900));
        Assert.Equal(SlideChoice.Private,g.Sample(0,85,1100));
        Assert.Equal(SlideChoice.Expand,g.Sample(0,0,1300));
    }

    [Fact]
    public async Task BridgeFramesAndOriginAreBounded()
    {
        Assert.True(NativeBridge.IsHost([NativeBridge.Origin, "--parent-window=0"]));
        Assert.False(NativeBridge.IsHost(["chrome-extension://unknown/"]));
        Assert.False(NativeBridge.IsHost([NativeBridge.Origin,"--open"]));
        using var data = new MemoryStream([0xff,0xff,0xff,0x7f]);
        await Assert.ThrowsAsync<InvalidDataException>(() => NativeBridge.ReadAsync<Request>(data,default));
        var result = await NativeBridge.DeliverAsync(new Delivery("Default", [], "New", null,0), _ => 42, 40);
        Assert.True(result.Unavailable);
    }

    [Fact]
    public async Task OneShotBridgeRequiresDeliveryAndReceipt()
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        await NativeBridge.WriteAsync(input, new Receipt(Opened:2), default);
        input.Position = 0;
        Task? forward = null;
        var result = await NativeBridge.DeliverAsync(
            new Delivery("Default",["https://a.example/","https://b.example/"],"Focus",null,0),
            ticket => { forward = NativeBridge.ForwardAsync(ticket.ToString("N"),input,output); return 73; });
        await forward!;
        Assert.Equal(2,result.Opened);
        Assert.Equal(73,result.ProcessId);
        output.Position = 0;
        Assert.Equal(2,(await NativeBridge.ReadAsync<Delivery>(output,default)).Urls.Length);
        Assert.True((await NativeBridge.ReadAsync<JsonElement>(output,default)).GetProperty("done").GetBoolean());
    }

    [Fact]
    public void NativeRegistrationOnlyRemovesOwnedFiles()
    {
        using var directory = new DualTestDirectory();
        var context = RegistrationTestContext.Create(Path.Combine(directory.FullName,"ChromeSwitch.exe"));
        var registered = context.Service.RegisterNative();
        Assert.True(registered.IsSuccess, registered.Error?.UserMessage);
        Assert.True(context.Service.NativeRegistered());
        var marker = Path.Combine(directory.FullName,NativeBridge.Marker);
        File.WriteAllText(marker,"changed");
        Assert.False(context.Service.RegisterNative().IsSuccess);
        Assert.True(context.Service.Cleanup().IsSuccess);
        Assert.Equal("changed",File.ReadAllText(marker));
        Assert.False(File.Exists(Path.Combine(directory.FullName,NativeBridge.Manifest)));
    }
}

internal sealed class DualTestDirectory : IDisposable
{
    internal string FullName { get; } = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(FullName, true);
}

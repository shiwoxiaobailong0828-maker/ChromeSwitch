using System.IO;
using System.Text.Json;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Companion;
using ChromeSwitch.SystemLayer.Processes;
using ChromeSwitch.Tests.SystemLayerTests;
using ChromeSwitch.UI.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class DeliveryTests
{
    private const string Url = "https://news.example/story?id=42#details";

    [Fact]
    public async Task UnknownOutcomeNeverAllowsAnAutomaticFallback()
    {
        foreach (var reply in new[] { new Receipt(), new Receipt(Opened: 2),
            new Receipt(Opened: 1, Unavailable: true, Error: "lost focus"), new Receipt(Failed:-1, Opened:2) })
        {
            using var input = new MemoryStream();
            using var output = new MemoryStream();
            await NativeBridge.WriteAsync(input, reply, default);
            input.Position = 0;
            Task? forward = null;
            var result = await NativeBridge.DeliverAsync(new("Default", [Url], "Focus", null, 0),
                ticket => { forward = NativeBridge.ForwardAsync(ticket.ToString("N"), input, output); return 7; });
            await forward!;
            Assert.False(result.Ok);
            Assert.False(result.Unavailable);
            Assert.Equal(0, result.Failed);
            Assert.Contains("未确认", result.Error);
        }
    }

    [Fact]
    public void BindingRequiresExplicitConfirmationAndARejectedJobCanBeRetried()
    {
        var bind = new Delivery("Default", [], "New", null, 0, true);
        Assert.False(new Receipt().Confirms(bind));
        Assert.True(new Receipt(Bound:true).Confirms(bind));
        var delivery = bind with { Bind=false, Urls=[Url, Url] };
        Assert.True(new Receipt(Failed:2, Error:"permissions", Unavailable:true).Confirms(delivery));
        Assert.False(new Receipt(Opened:1, Failed:1, Error:"partial", Unavailable:true).Confirms(delivery));
        Assert.True(new Receipt(Opened:1, Failed:1).Confirms(delivery));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyKnownFailedSideIsOfferedForRetry(bool retry)
    {
        var calls = new List<int>();
        var prompts = new List<string>();
        var result = await DualController.OpenSidesAsync(-1, slot =>
        {
            calls.Add(slot);
            return Task.FromResult(calls.Count == 2 ? new Receipt(Failed:1) : new Receipt(Opened:1));
        }, (message, allowed) => { Assert.True(allowed); prompts.Add(message); return retry; });
        Assert.Contains("仅重试账号 B", Assert.Single(prompts));
        Assert.True(result.Any);
        Assert.Equal(retry, result.Error == null);
        Assert.Equal(retry ? new[] {0,1,1} : new[] {0,1}, calls);
    }

    [Fact]
    public async Task LostAcknowledgmentAndFailedWindowResizeDoNotDuplicateAnOpen()
    {
        var calls = new List<int>();
        var result = await DualController.OpenSidesAsync(-1, slot =>
        {
            calls.Add(slot);
            return Task.FromResult(new Receipt(Opened:slot, Error:"incomplete"));
        }, (_, retry) => { Assert.False(retry); return true; });
        Assert.Equal(new[] {0,1}, calls);
        Assert.True(result.Any);
        Assert.Contains("账号 A", result.Error);
        Assert.Contains("账号 B", result.Error);
    }

    [Fact]
    public async Task OneTabTransfersAlsoRequireAPairedReceiverAndRespectToggles()
    {
        using var directory = new DualTestDirectory();
        var context = RegistrationTestContext.Create(Path.Combine(directory.FullName,"ChromeSwitch.exe"));
        var resolver = new FakeTargetResolver();
        var controller = new DualController(new JsonConfigRepository(Path.Combine(directory.FullName,"config.json"),
            new HostNameNormalizer()), resolver, new BrowserLauncher(), context.Service,
            global::System.Windows.Threading.Dispatcher.CurrentDispatcher);
        controller.Apply(AppConfig.Empty with { Dual = new DualSettings { A="Default", B="Profile 1", AllowSplit=false } });
        async Task<JsonElement> RequestAsync(string action, string profile="Default") =>
            JsonSerializer.SerializeToElement(await controller.HandleAsync(new Request(action,profile,[Url])));
        var split = await RequestAsync("split");
        Assert.Contains("未启用",split.GetProperty("error").GetString());
        Assert.True((await RequestAsync("switch","Profile 3")).GetProperty("picker").GetBoolean());
        Assert.Empty(resolver.Targets);
        var single = await RequestAsync("switch");
        Assert.True(single.GetProperty("picker").GetBoolean());
        Assert.False(single.GetProperty("ok").GetBoolean());
        var stale = await RequestAsync("batch","Profile 1");
        Assert.Contains("目标账号已变更", stale.GetProperty("error").GetString());
        var status = await RequestAsync("status","Profile 1");
        var destination = status.GetProperty("destination").GetString();
        Assert.Equal("Default",destination);
        var batch = JsonSerializer.SerializeToElement(await controller.HandleAsync(
            new Request("batch","Profile 1",[Url], Destination:destination)));
        Assert.False(batch.GetProperty("ok").GetBoolean());
        Assert.False(batch.GetProperty("picker").GetBoolean());
        Assert.Contains("失败 1", batch.GetProperty("summary").GetString());
        Assert.Equal(new[] {"Profile 1","Default"},resolver.Targets.Select(t=>t.Id));
    }
}

using System.IO;
using System.Windows;
using System.Windows.Threading;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Companion;
using ChromeSwitch.SystemLayer.Processes;
using ChromeSwitch.SystemLayer.Registration;

namespace ChromeSwitch.UI.Services;

internal sealed class DualController(
    JsonConfigRepository repository,
    IOpenTargetResolver resolver,
    BrowserLauncher launcher,
    WindowsRegistrationService registration,
    Dispatcher dispatcher)
{
    private readonly UrlValidator _validator = new(new HostNameNormalizer());
    internal DualSettings Settings { get; private set; } = new();
    internal bool StripTracking { get; set; }

    internal void Apply(AppConfig config)
    {
        Settings = config.Dual;
        StripTracking = config.StripTrackingParameters;
    }

    internal async Task<string?> SaveAsync(DualSettings settings)
    {
        var saved = await repository.SaveDualAsync(settings);
        if (saved.Value == null) return saved.Error!.UserMessage;
        Apply(saved.Value);
        return null;
    }

    internal ValidatedUrl? ConfirmRedirect(ValidatedUrl input)
    {
        if (!Settings.Unwrap || RedirectLink.Extract(input) is not { } target) return input;
        var choice = MessageBox.Show($"中转站  {input.NormalizedHost}\n目标站  {target.NormalizedHost}\n\n" +
            "是：使用目标网址    否：保留原链接    取消：停止",
            "ChromeSwitch · 确认跳转", MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
            MessageBoxResult.Cancel);
        return choice == MessageBoxResult.Yes ? target : choice == MessageBoxResult.No ? input : null;
    }

    private async Task<ResolvedLaunchTarget?> ResolveAsync(string id) =>
        (await resolver.ResolveAsync(new OpenTarget(OpenTargetKind.ChromeProfile, id), CancellationToken.None)).Value;

    internal bool Registered => registration.NativeRegistered();
    internal async Task<string> ConnectAsync()
    {
        if (!Settings.Paired) return "请先选择 A 和 B。";
        var result = registration.RegisterNative();
        if (!result.IsSuccess) return result.Error!.UserMessage;
        var messages = new List<string>();
        foreach (var id in new[] { Settings.A!, Settings.B! })
        {
            var target = await ResolveAsync(id);
            var reply = target == null ? new Receipt(Error: "未找到账号") :
                await NativeBridge.DeliverAsync(new Delivery(id, [], "New", null, Settings.Slot(id), true),
                    ticket => launcher.OpenHandoff(target, ticket));
            messages.Add((Settings.Slot(id) == 0 ? "A" : "B") + (reply.Ok ? " 已连接" : " · " + reply.Error));
        }
        return string.Join("\n", messages);
    }

    internal Task<OperationResult<ProcessLaunchResult>> LaunchAsync(LaunchRequest request)
    {
        if (request.Mode != LaunchMode.Normal || request.Target.Target.Kind != OpenTargetKind.ChromeProfile ||
            Settings.Duplicates == DuplicatePolicy.New || Settings.Slot(request.Target.Target.Id) < 0)
            return Task.FromResult(launcher.Launch(request));
        return dispatcher.InvokeAsync(async () =>
        {
            var r = await SendAsync(request.Target, [request.Url], null, true);
            return r.Ok
                ? OperationResult<ProcessLaunchResult>.Success(new(r.ProcessId))
                : OperationResult<ProcessLaunchResult>.Failure(new("PAIR_OPEN", r.Error ?? r.Summary));
        }).Task.Unwrap();
    }

    private async Task<Receipt> SendAsync(ResolvedLaunchTarget target, ValidatedUrl[] urls,
        SplitLayout? layout, bool allowFallback, bool requireReceipt = false)
    {
        var slot = Settings.Slot(target.Target.Id);
        var policy = Settings.Duplicates;
        if (requireReceipt || layout != null || policy != DuplicatePolicy.New || urls.Length > 1)
        {
            var job = new Delivery(target.Target.Id, urls.Select(x => x.OriginalText).ToArray(),
                policy.ToString(), layout?.ToString(), slot);
            var receipt = Registered
                ? await NativeBridge.DeliverAsync(job, ticket => launcher.OpenHandoff(target, ticket))
                : new Receipt(Error: "尚未连接浏览器扩展。", Failed: urls.Length, Unavailable: true);
            if (!receipt.Unavailable || !allowFallback) return receipt;
            var action = layout != null ? "无法分屏" : policy == DuplicatePolicy.New ? "无法确认接收" : "无法查重";
            if (MessageBox.Show($"{receipt.Error}\n{action}，要用账号 {(slot == 0 ? "A" : "B")} 普通打开吗？",
                "ChromeSwitch", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return receipt;
        }
        var launched = launcher.Launch(new LaunchRequest(target, urls[0], LaunchMode.Normal));
        return launched.IsSuccess ? new Receipt(Opened: 1, ProcessId: launched.Value!.ProcessId) :
            new Receipt(Error: launched.Error!.UserMessage, Failed: 1);
    }

    private async Task<Receipt> SendSlotAsync(int slot, ValidatedUrl[] urls, SplitLayout? layout, bool fallback, bool requireReceipt)
    {
        var id = slot == 0 ? Settings.A : Settings.B;
        if (id == null || await ResolveAsync(id) is not { } target)
            return new Receipt(Error: "账号已失效，请重新配对。", Failed: urls.Length, Unavailable: true);
        return await SendAsync(target, urls, layout, fallback, requireReceipt);
    }

    internal sealed record OpenOutcome(bool Any, string? Error);

    internal async Task<OpenOutcome> OpenAsync(ValidatedUrl url, int slot = -1, SplitLayout? layout = null,
        bool confirmRedirect = false, bool requireReceipt = false)
    {
        if (confirmRedirect)
        {
            if (ConfirmRedirect(url) is not { } accepted) return new(false, "已取消操作。");
            url = accepted;
        }
        if (!Settings.Paired || (slot < 0 && !Settings.AllowBoth) || (layout != null && !Settings.AllowSplit))
            return new(false, "请先配对并启用相应功能。");
        url = UrlSanitizer.ApplyIfNeeded(url, StripTracking);
        return await OpenSidesAsync(slot, side => SendSlotAsync(side, [url], layout, true, requireReceipt),
            (reason, retry) =>
            {
                if (retry)
                    return MessageBox.Show(reason, "ChromeSwitch", MessageBoxButton.YesNo,
                        MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
                MessageBox.Show(reason, "ChromeSwitch");
                return false;
            });
    }

    // Close the picker after a partial launch, but never report both sides as successful.
    internal static async Task<OpenOutcome> OpenSidesAsync(int slot, Func<int, Task<Receipt>> send,
        Func<string, bool, bool> prompt)
    {
        var any = false;
        var errors = new List<string>();
        foreach (var side in slot == -1 ? new[] { 0, 1 } : new[] { slot })
        {
            while (true)
            {
                var r = await send(side);
                any |= r.Opened > 0 || r.Reused > 0;
                if (r.Ok) break;
                var label = side == 0 ? "A" : "B";
                var reason = $"账号 {label} · {r.Error ?? r.Summary}";
                var retry = r.Opened == 0 && r.Reused == 0 && (r.Unavailable || r.Failed > 0);
                if (prompt(retry ? reason + $"\n仅重试账号 {label} 吗？" : reason, retry) && retry) continue;
                errors.Add(reason);
                break;
            }
        }
        return new(any, errors.Count > 0 ? string.Join("\n", errors) : null);
    }

    internal async Task<object> HandleAsync(Request request)
    {
        var slot = Settings.Slot(request.Profile);
        var destination = slot switch { 0 => Settings.B, 1 => Settings.A, _ => null };
        if (request.Action == "status")
            return new { paired = slot >= 0, slot, destination, Settings.AllowBatch, Settings.AllowSwitch,
                Settings.AllowBoth, Settings.AllowSplit };
        if (slot < 0) return new { picker = true, error = "请在管理中心重新连接 A 和 B。" };
        if (request.Action == "batch" && !string.Equals(request.Destination, destination, StringComparison.OrdinalIgnoreCase))
            return new { error = "目标账号已变更或助手版本不匹配。请重新打开新版扩展，确认目标后再传送。" };
        if (request.Urls is not { Length: > 0 and <= 100 } ||
            request.Urls.Sum(s => (long)(s?.Length ?? 0)) > 140000 ||
            request.Action != "batch" && request.Urls.Length != 1)
            return new { error = "请每批选择 1–100 个网页，并缩短过长的链接。" };
        var enabled = request.Action switch
        {
            "both" => Settings.AllowBoth,
            "split" => Settings.AllowBoth && Settings.AllowSplit,
            "switch" => Settings.AllowSwitch,
            "batch" => Settings.AllowBatch,
            _ => false
        };
        if (!enabled) return new { error = "此功能未启用，请检查双账号设置。" };
        var urls = new List<ValidatedUrl>();
        foreach (var text in request.Urls)
        {
            if (_validator.Validate(text).Value is not { } input) return new { error = "仅支持 HTTP 和 HTTPS 网页。" };
            if (ConfirmRedirect(input) is not { } url) return new { error = "已取消操作。" };
            urls.Add(UrlSanitizer.ApplyIfNeeded(url, StripTracking));
        }
        if (request.Action is "both" or "split")
        {
            var result = await OpenAsync(urls[0], layout: request.Action == "split" ? Settings.Layout : null,
                requireReceipt: true);
            return new { ok = result.Any && result.Error == null, error = result.Error };
        }
        var r = await SendSlotAsync(1 - slot, urls.ToArray(), null, false, true);
        var summary = (r with { Skipped = Math.Max(0, request.Skipped) }).Summary;
        return new { ok = r.Ok, error = r.Error, picker = r.Unavailable && request.Action == "switch",
            summary = r.Error != null && r.Failed + r.Opened + r.Reused == 0 ? null : summary };
    }

    internal async Task RunNativeAsync()
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        try
        {
            var request = await NativeBridge.ReadAsync<Request>(input, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(15));
            if (request is { Action: "receive", Ticket: not null })
            {
                await NativeBridge.ForwardAsync(request.Ticket, input, output);
                return;
            }
            var result = await HandleAsync(request);
            await NativeBridge.WriteAsync(output, result, CancellationToken.None);
        }
        catch (Exception)
        {
            try { await NativeBridge.WriteAsync(output, new { error = "本机连接中断或请求无效。" }, CancellationToken.None); }
            catch (IOException) { }
        }
    }
}

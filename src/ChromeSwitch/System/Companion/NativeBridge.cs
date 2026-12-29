using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Processes;

namespace ChromeSwitch.SystemLayer.Companion;

internal sealed record Request(string Action, string? Profile = null, string[]? Urls = null,
    string? Ticket = null, int Skipped = 0, string? Destination = null);
internal sealed record Delivery(string Profile, string[] Urls, string Policy, string? Layout, int Slot, bool Bind = false);
internal sealed record Receipt(int Opened = 0, int Reused = 0, int Failed = 0, int Skipped = 0,
    string? Error = null, bool Unavailable = false, int ProcessId = 0, bool Bound = false)
{
    internal bool Ok => Failed == 0 && Error == null && !Unavailable;
    internal bool Confirms(Delivery job)
    {
        if (Opened < 0 || Reused < 0 || Failed < 0 || Skipped != 0 ||
            (long)Opened + Reused + Failed != job.Urls.Length) return false;
        if (Unavailable && (Opened != 0 || Reused != 0 || string.IsNullOrWhiteSpace(Error))) return false;
        return job.Bind ? Bound == Ok : !Bound;
    }
    internal string Summary => $"新开 {Opened} · 已存在 {Reused} · 跳过 {Skipped} · 失败 {Failed}";
}

internal static class NativeBridge
{
    internal const string Origin = "chrome-extension://hkbifipbcpegappchmcbfmpjmimbdjli/";
    internal const string Name = "app.chromeswitch.companion";
    internal const string Marker = "ChromeSwitch.Connect.html";
    internal const string Manifest = "ChromeSwitch.Native.json";
    internal const string Page = """
        <!doctype html><html lang="zh-CN"><meta charset="utf-8"><title>ChromeSwitch</title>
        <meta http-equiv="Content-Security-Policy" content="default-src 'none';style-src 'unsafe-inline'">
        <body style="margin:12vh auto;max-width:32em;font:16px/1.8 system-ui;color:#51372b;background:#fff8ef">
        <h2>ChromeSwitch</h2>正在连接本机换号助手…
        <p>如果页面一直停留，请在此 Chrome 账号中加载新版扩展，再回到管理中心连接两个账号。此页可安全关闭。</p></body></html>
        """;

    private const int MaxBytes = 960 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { AllowDuplicateProperties = false };

    internal static bool IsHost(IReadOnlyList<string> args) =>
        args.Count is 1 or 2 && args[0] == Origin && (args.Count == 1 ||
        args[1].StartsWith("--parent-window=", StringComparison.Ordinal) && long.TryParse(args[1][16..], out _));

    internal static async Task WriteAsync<T>(Stream stream, T message, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Json);
        if (bytes.Length > MaxBytes) throw new InvalidDataException();
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    internal static async Task<T> ReadAsync<T>(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxBytes) throw new InvalidDataException();
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new InvalidDataException();
    }

    // The browser opens a fixed, local HTML page containing only a random ticket in
    // the fragment. URLs never go into its path, its query, or the filesystem.
    private static string PipeName(Guid ticket) => $"ChromeSwitch-{ticket:N}";

    internal static async Task ForwardAsync(string ticket, Stream input, Stream output)
    {
        if (!Guid.TryParseExact(ticket, "N", out var id)) throw new InvalidDataException();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var client = new NamedPipeClientStream(".", PipeName(id), PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(2000, timeout.Token).ConfigureAwait(false);
        var delivery = await ReadAsync<Delivery>(client, timeout.Token).ConfigureAwait(false);
        await WriteAsync(output, delivery, timeout.Token).ConfigureAwait(false);
        var reply = await ReadAsync<Receipt>(input, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
        await WriteAsync(client, reply, timeout.Token).ConfigureAwait(false);
        await ReadAsync<bool>(client, timeout.Token).ConfigureAwait(false);
        await WriteAsync(output, new { done = true }, timeout.Token).ConfigureAwait(false);
    }

    internal static async Task<Receipt> DeliverAsync(Delivery job, Func<Guid, int> start, int timeoutMs = 10000)
    {
        bool sent = false;
        try
        {
            var ticket = Guid.NewGuid();
            using var server = new NamedPipeServerStream(PipeName(ticket), PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            var pid = start(ticket);
            using var timeout = new CancellationTokenSource(timeoutMs);
            await server.WaitForConnectionAsync(timeout.Token).ConfigureAwait(false);
            timeout.CancelAfter(TimeSpan.FromSeconds(85));
            sent = true;
            await WriteAsync(server, job, timeout.Token).ConfigureAwait(false);
            var receipt = await ReadAsync<Receipt>(server, timeout.Token).ConfigureAwait(false);
            await WriteAsync(server, true, timeout.Token).ConfigureAwait(false);
            // A missing/partial receipt does not prove that opening failed. Never
            // retry a request whose side effects are unknown.
            if (!receipt.Confirms(job)) throw new InvalidDataException();
            return receipt with { ProcessId = pid };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException or
            OperationCanceledException or InvalidOperationException or JsonException or InvalidDataException or
            System.ComponentModel.Win32Exception or ArgumentException)
        {
            return new Receipt(Error: sent ? "扩展未确认结果，请先检查目标窗口，已停止自动重试。" :
                "无法连接目标账号的换号助手，请检查扩展和本机连接。", Unavailable: !sent);
        }
    }
}

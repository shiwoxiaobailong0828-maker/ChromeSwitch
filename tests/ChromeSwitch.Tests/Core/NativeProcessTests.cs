using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ChromeSwitch.SystemLayer.Companion;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class NativeProcessTests
{
    [Fact]
    public async Task WindowsExeReceivesNativeFramesAndForwardsOneJob()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName,"ChromeSwitch.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        var exe = Path.Combine(directory.FullName,"src","ChromeSwitch","bin",configuration,
            "net10.0-windows","win-x64","ChromeSwitch.exe");
        Assert.True(File.Exists(exe));
        using var host = new Process {
            StartInfo = new ProcessStartInfo(exe) {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                ArgumentList = { NativeBridge.Origin, "--parent-window=0" }
            }
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        Assert.True(host.Start());
        try
        {
            var input = host.StandardInput.BaseStream;
            var output = host.StandardOutput.BaseStream;
            Task? request = null;
            var job = new Delivery("Default", ["https://example.org/中文"], "Focus", null, 0);
            var send = NativeBridge.DeliverAsync(job,ticket =>
            {
                request = NativeBridge.WriteAsync(input, new Request("receive",Ticket:ticket.ToString("N")), timeout.Token);
                return host.Id;
            }, 20000);
            await request!;
            var delivery = await NativeBridge.ReadAsync<Delivery>(output,timeout.Token);
            Assert.Equal(job.Urls,delivery.Urls);
            await NativeBridge.WriteAsync(input,new Receipt(Reused:1),timeout.Token);
            var done = await NativeBridge.ReadAsync<JsonElement>(output,timeout.Token);
            Assert.True(done.GetProperty("done").GetBoolean());
            Assert.Equal(1,(await send).Reused);
            await host.WaitForExitAsync(timeout.Token);
            Assert.Equal(0,host.ExitCode);
        }
        finally
        {
            if (!host.HasExited) host.Kill();
        }
    }
}

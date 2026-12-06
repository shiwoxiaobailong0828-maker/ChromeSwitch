using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Persistence;

[Collection("真多进程测试")]
public sealed class MultiProcessPersistenceTests
{
    [Fact]
    public async Task 多个真实子进程保存不同主机时全部保留且写入期间可解析()
    {
        using var directory = new TestTempDirectory();
        var probes = Enumerable.Range(0, 8)
            .Select(index => StartProbe(directory.Path, "upsert", $"host{index}.example", $"Profile {index}"))
            .ToArray();
        Exception? parseFailure = null;
        var stopwatch = Stopwatch.StartNew();
        while (probes.Any(probe => !probe.Process.HasExited) && stopwatch.Elapsed < TimeSpan.FromSeconds(30))
        {
            parseFailure = TryParseCurrentRules(directory.FilePath("rules.json")) ?? parseFailure;
            await Task.Delay(40);
        }

        var results = await Task.WhenAll(probes.Select(WaitProbeAsync));
        Assert.All(results, AssertSucceeded);
        Assert.Null(parseFailure);
        var current = await CreateRules(directory.FilePath("rules.json")).LoadAsync(CancellationToken.None);
        Assert.True(current.IsSuccess, current.FatalError?.UserMessage);
        Assert.Equal(8, current.Rules.Count);
        Assert.Equal(
            Enumerable.Range(0, 8).Select(index => $"host{index}.example").Order(),
            current.Rules.Select(rule => rule.Host).Order());
    }

    [Fact]
    public async Task 同主机真实竞争只有一项且明确最后提交者胜出()
    {
        using var directory = new TestTempDirectory();
        var probes = Enumerable.Range(0, 6)
            .Select(index => StartProbe(directory.Path, "upsert", "Example.COM.", $"Profile {index}"))
            .ToArray();
        var results = await Task.WhenAll(probes.Select(WaitProbeAsync));
        Assert.All(results, AssertSucceeded);

        AssertSucceeded(await RunProbeAsync(directory.Path, "upsert", "example.com", "Profile Final"));
        var current = await CreateRules(directory.FilePath("rules.json")).LoadAsync(CancellationToken.None);
        var rule = Assert.Single(current.Rules);
        Assert.Equal("example.com", rule.Host);
        Assert.Equal("Profile Final", rule.Target.Id);
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(directory.FilePath("rules.json")));
        Assert.Single(json.RootElement.GetProperty("rules").EnumerateArray());
    }

    [Fact]
    public async Task 两类配置由真实子进程并发保存不会互覆()
    {
        using var directory = new TestTempDirectory();
        var probes = Enumerable.Range(0, 4).SelectMany(_ => new[]
        {
            StartProbe(directory.Path, "config-chrome"),
            StartProbe(directory.Path, "config-other"),
        }).ToArray();
        var results = await Task.WhenAll(probes.Select(WaitProbeAsync));

        Assert.All(results, AssertSucceeded);
        var current = await CreateConfig(directory.FilePath("config.json")).LoadAsync(CancellationToken.None);
        Assert.True(current.IsSuccess, current.FatalError?.UserMessage);
        Assert.Equal(["Profile 1", "Default"], current.Config.ChromeProfiles.Order);
        Assert.Equal(["Profile 2"], current.Config.ChromeProfiles.Hidden);
        Assert.Equal(["Firefox", "MSEdge"], current.Config.OtherBrowsers.Order);
        Assert.Equal(["MSEdge"], current.Config.OtherBrowsers.Hidden);
    }

    [Fact]
    public async Task 子进程直接退出遗弃Mutex后仓储重读最新文件并恢复()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {"schemaVersion":1,"rules":[{"host":"before.example","target":{"kind":"chromeProfile","id":"Default"}}]}
            """);
        AssertSucceeded(await RunProbeAsync(directory.Path, "abandon-lock"));

        var repository = CreateRules(path);
        var save = await repository.UpsertAsync(
            "after.example",
            new ChromeSwitch.Core.Models.OpenTarget(
                ChromeSwitch.Core.Models.OpenTargetKind.ChromeProfile,
                "Profile 1"),
            CancellationToken.None);
        Assert.True(save.IsSuccess, save.Error?.UserMessage);
        var current = await repository.LoadAsync(CancellationToken.None);
        Assert.Equal(["after.example", "before.example"], current.Rules.Select(rule => rule.Host).Order());
        var second = await repository.DeleteAsync("after.example", CancellationToken.None);
        Assert.True(second.IsSuccess, second.Error?.UserMessage);
    }

    [Fact]
    public async Task 真实子进程持锁导致超时并在释放后可重试()
    {
        using var directory = new TestTempDirectory();
        var probe = StartProbe(directory.Path, "hold-lock");
        try
        {
            await WaitForFileAsync(directory.FilePath("hold-ready.txt"), TimeSpan.FromSeconds(5));
            var repository = CreateRules(directory.FilePath("rules.json"));
            var timedOut = await repository.UpsertAsync(
                "timeout.example",
                new ChromeSwitch.Core.Models.OpenTarget(
                    ChromeSwitch.Core.Models.OpenTargetKind.ChromeProfile,
                    "Default"),
                CancellationToken.None);
            Assert.False(timedOut.IsSuccess);
            Assert.Equal("LOCK_TIMEOUT", timedOut.Error!.Code);
        }
        finally
        {
            await File.WriteAllTextAsync(directory.FilePath("hold-release.txt"), "释放");
            AssertSucceeded(await WaitProbeAsync(probe));
        }

        var retry = await CreateRules(directory.FilePath("rules.json")).UpsertAsync(
            "retry.example",
            new ChromeSwitch.Core.Models.OpenTarget(
                ChromeSwitch.Core.Models.OpenTargetKind.ChromeProfile,
                "Default"),
            CancellationToken.None);
        Assert.True(retry.IsSuccess, retry.Error?.UserMessage);
    }

    [Fact]
    public async Task 不同子进程会话保留各自原始URL()
    {
        using var directory = new TestTempDirectory();
        const string firstUrl = "https://one.example/a%22b?x=1";
        const string secondUrl = "https://two.example/c?next=--incognito&x=2";

        var first = await RunProbeAsync(directory.Path, "session", firstUrl);
        var second = await RunProbeAsync(directory.Path, "session", secondUrl);

        AssertSucceeded(first);
        AssertSucceeded(second);
        Assert.Equal(firstUrl, first.StandardOutput.Trim());
        Assert.Equal(secondUrl, second.StandardOutput.Trim());
        Assert.NotEqual(first.StandardOutput, second.StandardOutput);
    }

    [Fact]
    public void 未传探针参数时测试入口保持VSTest默认行为()
    {
        Assert.Equal(0, global::ChromeSwitch.Tests.Program.Main([]));
    }

    [Fact]
    public void 只有测试程序集包含并发探针标记生产程序集没有测试入口()
    {
        const string marker = "--concurrency-probe";
        var production = File.ReadAllBytes(typeof(UrlValidator).Assembly.Location);
        var tests = File.ReadAllBytes(typeof(global::ChromeSwitch.Tests.Program).Assembly.Location);

        Assert.True(ContainsMarker(tests, marker), "测试程序集缺少真实探针标记。");
        Assert.False(ContainsMarker(production, marker), "生产程序集不得包含测试探针标记。");
    }

    private static bool ContainsMarker(byte[] content, string marker)
    {
        return content.AsSpan().IndexOf(Encoding.ASCII.GetBytes(marker)) >= 0 ||
               content.AsSpan().IndexOf(Encoding.Unicode.GetBytes(marker)) >= 0;
    }

    private static JsonRuleRepository CreateRules(string path) => new(path, new HostNameNormalizer());

    private static JsonConfigRepository CreateConfig(string path) => new(path, new HostNameNormalizer());

    private static ProbeProcess StartProbe(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo
        {
            FileName = "dotnet",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(typeof(global::ChromeSwitch.Tests.Program).Assembly.Location);
        start.ArgumentList.Add("--concurrency-probe");
        start.ArgumentList.Add(arguments[0]);
        start.ArgumentList.Add(directory);
        foreach (var argument in arguments.Skip(1))
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动真实测试子进程。");
        return new ProbeProcess(
            process,
            process.StandardOutput.ReadToEndAsync(),
            process.StandardError.ReadToEndAsync());
    }

    private static async Task<ProbeResult> RunProbeAsync(string directory, params string[] arguments)
    {
        return await WaitProbeAsync(StartProbe(directory, arguments));
    }

    private static async Task<ProbeResult> WaitProbeAsync(ProbeProcess probe)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await probe.Process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!probe.Process.HasExited)
            {
                probe.Process.Kill(entireProcessTree: true);
                await probe.Process.WaitForExitAsync();
            }

            throw new TimeoutException("真实测试子进程超过 30 秒，已强制清理。");
        }

        var result = new ProbeResult(
            await probe.StandardOutput,
            await probe.StandardError,
            probe.Process.ExitCode);
        probe.Process.Dispose();
        return result;
    }

    private static async Task WaitForFileAsync(string path, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!File.Exists(path) && stopwatch.Elapsed < timeout)
        {
            await Task.Delay(50);
        }

        Assert.True(File.Exists(path), $"子进程未在时限内创建就绪标记：{Path.GetFileName(path)}");
    }

    private static Exception? TryParseCurrentRules(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var json = JsonDocument.Parse(stream);
            _ = json.RootElement.GetProperty("rules").GetArrayLength();
            return null;
        }
        catch (JsonException exception)
        {
            return exception;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void AssertSucceeded(ProbeResult result)
    {
        Assert.True(result.ExitCode == 0, $"子进程退出码 {result.ExitCode}：{result.StandardError}");
    }

    private sealed record ProbeProcess(
        Process Process,
        Task<string> StandardOutput,
        Task<string> StandardError);

    private sealed record ProbeResult(string StandardOutput, string StandardError, int ExitCode);
}

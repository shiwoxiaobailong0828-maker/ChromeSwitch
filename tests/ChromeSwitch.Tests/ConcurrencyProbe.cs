using System.Diagnostics;
using System.IO;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;

namespace ChromeSwitch.Tests;

internal static class ConcurrencyProbe
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 2)
        {
            return Fail("探针缺少操作或隔离目录。");
        }

        var operation = args[0];
        var directory = Path.GetFullPath(args[1]);
        if (!Directory.Exists(directory))
        {
            return Fail("探针隔离目录不存在。");
        }

        switch (operation)
        {
            case "upsert" when args.Length == 4:
            {
                var repository = CreateRules(directory);
                var result = await repository.UpsertAsync(
                    args[2],
                    new OpenTarget(OpenTargetKind.ChromeProfile, args[3]),
                    CancellationToken.None).ConfigureAwait(false);
                return result.IsSuccess ? 0 : Fail(result.Error!.UserMessage);
            }
            case "config-chrome" when args.Length == 2:
            {
                var result = await CreateConfig(directory).SaveChromePreferencesAsync(
                    new ChromeDisplayPreferences(["Profile 1", "Default"], ["Profile 2"]),
                    CancellationToken.None).ConfigureAwait(false);
                return result.IsSuccess ? 0 : Fail(result.Error!.UserMessage);
            }
            case "config-other" when args.Length == 2:
            {
                var result = await CreateConfig(directory).SaveOtherBrowserPreferencesAsync(
                    new OtherBrowserDisplayPreferences(["Firefox", "MSEdge"], ["MSEdge"]),
                    CancellationToken.None).ConfigureAwait(false);
                return result.IsSuccess ? 0 : Fail(result.Error!.UserMessage);
            }
            case "abandon-lock" when args.Length == 2:
            {
                var fileLock = new CrossProcessFileLock(Path.Combine(directory, "rules.json"));
                var ready = Path.Combine(directory, "abandon-ready.txt");
                var result = fileLock.Run(() =>
                {
                    File.WriteAllText(ready, Environment.ProcessId.ToString());
                    Environment.Exit(0);
                    return OperationResult<bool>.Success(true);
                });
                return result.IsSuccess ? 0 : Fail(result.Error!.UserMessage);
            }
            case "hold-lock" when args.Length == 2:
            {
                var fileLock = new CrossProcessFileLock(Path.Combine(directory, "rules.json"));
                var ready = Path.Combine(directory, "hold-ready.txt");
                var release = Path.Combine(directory, "hold-release.txt");
                var result = fileLock.Run(() =>
                {
                    File.WriteAllText(ready, Environment.ProcessId.ToString());
                    var stopwatch = Stopwatch.StartNew();
                    while (!File.Exists(release) && stopwatch.Elapsed < TimeSpan.FromSeconds(15))
                    {
                        Thread.Sleep(50);
                    }

                    return File.Exists(release)
                        ? OperationResult<bool>.Success(true)
                        : OperationResult<bool>.Failure(new UserError("PROBE_TIMEOUT", "父进程未释放合成锁。"));
                });
                return result.IsSuccess ? 0 : Fail(result.Error!.UserMessage);
            }
            case "session" when args.Length == 3:
            {
                var validation = new UrlValidator(new HostNameNormalizer()).Validate(args[2]);
                if (!validation.IsSuccess)
                {
                    return Fail(validation.Error!.UserMessage);
                }

                var session = PickerSession.Create(validation.Value!, PickerOrigin.ExternalUrl, false);
                Console.Out.WriteLine(session.Url.OriginalText);
                return 0;
            }
            default:
                return Fail("探针操作或参数数量无效。");
        }
    }

    private static JsonRuleRepository CreateRules(string directory)
    {
        return new JsonRuleRepository(
            Path.Combine(directory, "rules.json"),
            new HostNameNormalizer());
    }

    private static JsonConfigRepository CreateConfig(string directory)
    {
        return new JsonConfigRepository(
            Path.Combine(directory, "config.json"),
            new HostNameNormalizer());
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine($"并发探针失败：{message}");
        return 2;
    }
}

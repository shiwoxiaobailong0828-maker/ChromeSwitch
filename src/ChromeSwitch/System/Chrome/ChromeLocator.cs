using System.IO;
using System.Security;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Browsers;
using ChromeSwitch.SystemLayer.Files;
using ChromeSwitch.SystemLayer.Registry;
using Microsoft.Win32;

namespace ChromeSwitch.SystemLayer.Chrome;

public sealed class ChromeLocator : IChromeLocator
{
    private const string AppPaths = @"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe";
    private static readonly (RegistryHive Hive, RegistryView View)[] Views =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64),
        (RegistryHive.CurrentUser, RegistryView.Registry32),
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
    ];

    private readonly IRegistryBackend _registry;
    private readonly IReadOnlyDictionary<string, string?> _environment;
    private readonly RegisteredCommandParser _commandParser;

    public ChromeLocator()
        : this(
            new WindowsRegistryBackend(),
            new PhysicalLocalFileSystem(),
            CreateEnvironment())
    {
    }

    internal ChromeLocator(
        IRegistryBackend registry,
        ILocalFileSystem fileSystem,
        IReadOnlyDictionary<string, string?> environment)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        ArgumentNullException.ThrowIfNull(fileSystem);
        _commandParser = new RegisteredCommandParser(fileSystem);
    }

    public Task<OperationResult<ChromeInstallation>> LocateAsync(
        CancellationToken cancellationToken)
    {
        return Task.Run(() => Locate(cancellationToken), cancellationToken);
    }

    private OperationResult<ChromeInstallation> Locate(CancellationToken cancellationToken)
    {
        UserError? readError = null;
        foreach (var location in Views)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var key = _registry.OpenKey(location.Hive, location.View, AppPaths, writable: false);
                if (key is null ||
                    !key.TryGetValue(null, out var value) ||
                    value.Data is not string command)
                {
                    continue;
                }

                var parsed = _commandParser.Parse(command);
                if (parsed.IsSuccess &&
                    string.Equals(
                        Path.GetFileName(parsed.Value),
                        "chrome.exe",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return OperationResult<ChromeInstallation>.Success(
                        new ChromeInstallation(parsed.Value!));
                }
            }
            catch (Exception exception) when (IsDiscoveryException(exception))
            {
                readError = new UserError(
                    "CHROME_DISCOVERY_FAILED",
                    "读取 Chrome 安装登记信息失败。");
            }
        }

        foreach (var variable in new[] { "ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA" })
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_environment.TryGetValue(variable, out var root) ||
                string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var candidate = Path.Combine(
                root,
                "Google",
                "Chrome",
                "Application",
                "chrome.exe");
            var parsed = _commandParser.Parse(candidate);
            if (parsed.IsSuccess)
            {
                return OperationResult<ChromeInstallation>.Success(
                    new ChromeInstallation(parsed.Value!));
            }
        }

        return OperationResult<ChromeInstallation>.Failure(readError ?? new UserError(
            "CHROME_NOT_FOUND",
            "未找到标准稳定版 Google Chrome。"));
    }

    private static IReadOnlyDictionary<string, string?> CreateEnvironment()
    {
        return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ProgramFiles"] = Environment.GetEnvironmentVariable("ProgramFiles"),
            ["ProgramFiles(x86)"] = Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            ["LOCALAPPDATA"] = Environment.GetEnvironmentVariable("LOCALAPPDATA"),
        };
    }

    private static bool IsDiscoveryException(Exception exception)
    {
        return exception is IOException or
            UnauthorizedAccessException or
            SecurityException or
            ArgumentException or
            InvalidOperationException;
    }
}

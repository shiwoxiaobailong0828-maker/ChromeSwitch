using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Files;
using ChromeSwitch.SystemLayer.Registry;
using Microsoft.Win32;

namespace ChromeSwitch.SystemLayer.Browsers;

internal interface ILocalizedStringResolver
{
    string? Resolve(string indirectText);
}

internal sealed class WindowsLocalizedStringResolver : ILocalizedStringResolver
{
    public string? Resolve(string indirectText)
    {
        var buffer = new StringBuilder(4096);
        var result = SHLoadIndirectString(indirectText, buffer, buffer.Capacity, IntPtr.Zero);
        return result >= 0 && buffer.Length > 0 ? buffer.ToString() : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(
        string source,
        StringBuilder output,
        int outputCapacity,
        IntPtr reserved);
}

public sealed class RegistryBrowserDiscovery : IOtherBrowserDiscovery
{
    private const string ClientsPath = @"Software\Clients\StartMenuInternet";
    private static readonly (RegistryHive Hive, RegistryView View)[] Views =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64),
        (RegistryHive.CurrentUser, RegistryView.Registry32),
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
    ];

    private readonly IRegistryBackend _registry;
    private readonly RegisteredCommandParser _commandParser;
    private readonly ILocalizedStringResolver _localizedStringResolver;
    private readonly string _currentExecutablePath;

    public RegistryBrowserDiscovery()
        : this(
            new WindowsRegistryBackend(),
            new PhysicalLocalFileSystem(),
            Environment.ProcessPath ?? string.Empty,
            new WindowsLocalizedStringResolver())
    {
    }

    internal RegistryBrowserDiscovery(
        IRegistryBackend registry,
        ILocalFileSystem fileSystem,
        string currentExecutablePath,
        ILocalizedStringResolver localizedStringResolver)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        ArgumentNullException.ThrowIfNull(fileSystem);
        _commandParser = new RegisteredCommandParser(fileSystem);
        _localizedStringResolver = localizedStringResolver ??
            throw new ArgumentNullException(nameof(localizedStringResolver));
        _currentExecutablePath = string.IsNullOrWhiteSpace(currentExecutablePath)
            ? string.Empty
            : Path.GetFullPath(currentExecutablePath);
    }

    public Task<CatalogReadResult<OtherBrowser>> DiscoverAsync(
        CancellationToken cancellationToken)
    {
        return Task.Run(() => Discover(cancellationToken), cancellationToken);
    }

    private CatalogReadResult<OtherBrowser> Discover(CancellationToken cancellationToken)
    {
        var items = new List<OtherBrowser>();
        var warnings = new List<UserError>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failedViews = 0;
        foreach (var location in Views)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var clients = _registry.OpenKey(
                    location.Hive,
                    location.View,
                    ClientsPath,
                    writable: false);
                if (clients is null)
                {
                    continue;
                }

                foreach (var registrationId in clients.GetSubKeyNames()
                             .OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!seen.Add(registrationId))
                    {
                        warnings.Add(new UserError(
                            "BROWSER_DUPLICATE",
                            $"浏览器登记 ID {registrationId} 在多个视图重复，已按固定顺序保留第一项。"));
                        continue;
                    }

                    if (registrationId.Equals("ChromeSwitch", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    try
                    {
                        var browser = ReadBrowser(clients, registrationId, warnings);
                        if (browser is not null)
                        {
                            items.Add(browser);
                        }
                    }
                    catch (Exception exception) when (IsDiscoveryException(exception))
                    {
                        warnings.Add(new UserError(
                            "BROWSER_INVALID",
                            $"浏览器登记项 {registrationId} 无法读取，已跳过。"));
                    }
                }
            }
            catch (Exception exception) when (IsDiscoveryException(exception))
            {
                failedViews++;
                warnings.Add(new UserError(
                    "BROWSER_VIEW_FAILED",
                    "一个注册表视图中的浏览器登记信息无法读取。"));
            }
        }

        if (failedViews == Views.Length)
        {
            return CatalogReadResult<OtherBrowser>.Failure(new UserError(
                "BROWSER_DISCOVERY_FAILED",
                "无法读取其他浏览器的登记信息。"), warnings);
        }

        return CatalogReadResult<OtherBrowser>.Success(items, warnings);
    }

    private OtherBrowser? ReadBrowser(
        IRegistryKeyHandle clients,
        string registrationId,
        List<UserError> warnings)
    {
        if (!TargetIdValidator.IsValid(registrationId))
        {
            warnings.Add(new UserError("BROWSER_INVALID", "一个浏览器登记 ID 无效，已跳过。"));
            return null;
        }

        using var client = clients.OpenSubKey(registrationId, writable: false);
        if (client is null)
        {
            return null;
        }

        var displayName = ReadDisplayName(client, registrationId, warnings);
        using var command = client.OpenSubKey(@"shell\open\command", writable: false);
        if (command is null ||
            !command.TryGetValue(null, out var commandValue) ||
            commandValue.Data is not string commandText)
        {
            warnings.Add(new UserError(
                "BROWSER_INVALID",
                $"浏览器登记项 {registrationId} 缺少启动路径，已跳过。"));
            return null;
        }

        var parsed = _commandParser.Parse(commandText);
        if (!parsed.IsSuccess)
        {
            warnings.Add(new UserError(
                "BROWSER_INVALID",
                $"浏览器登记项 {registrationId} 的启动路径无效，已跳过。"));
            return null;
        }

        var executablePath = parsed.Value!;
        if (string.Equals(
                Path.GetFileName(executablePath),
                "chrome.exe",
                StringComparison.OrdinalIgnoreCase) ||
            displayName.Equals("Google Chrome", StringComparison.OrdinalIgnoreCase) ||
            registrationId.Equals("Google Chrome", StringComparison.OrdinalIgnoreCase) ||
            registrationId.Equals("Chrome", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(_currentExecutablePath) &&
            string.Equals(
                Path.GetFullPath(executablePath),
                _currentExecutablePath,
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new OtherBrowser(registrationId, displayName, executablePath);
    }

    private string ReadDisplayName(
        IRegistryKeyHandle client,
        string registrationId,
        List<UserError> warnings)
    {
        if (client.TryGetValue(null, out var defaultValue) &&
            defaultValue.Data is string defaultName &&
            !string.IsNullOrWhiteSpace(defaultName))
        {
            return defaultName;
        }

        if (client.TryGetValue("LocalizedString", out var localizedValue) &&
            localizedValue.Data is string indirectText &&
            indirectText.StartsWith("@", StringComparison.Ordinal))
        {
            try
            {
                var resolved = _localizedStringResolver.Resolve(indirectText);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    return resolved;
                }
            }
            catch (Exception exception) when (
                exception is IOException or
                UnauthorizedAccessException or
                ArgumentException or
                ExternalException)
            {
                warnings.Add(new UserError(
                    "BROWSER_NAME_FALLBACK",
                    $"浏览器 {registrationId} 的本地化名称读取失败，已使用登记 ID。"));
            }
        }

        return registrationId;
    }

    private static bool IsDiscoveryException(Exception exception)
    {
        return exception is IOException or
            UnauthorizedAccessException or
            SecurityException or
            ArgumentException or
            InvalidOperationException or
            ExternalException;
    }
}

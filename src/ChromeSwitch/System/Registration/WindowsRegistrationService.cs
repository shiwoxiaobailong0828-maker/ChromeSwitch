using System.Text.Json;
using ChromeSwitch.SystemLayer.Companion;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Files;
using ChromeSwitch.SystemLayer.Paths;
using ChromeSwitch.SystemLayer.Registry;
using Microsoft.Win32;

namespace ChromeSwitch.SystemLayer.Registration;

public sealed class WindowsRegistrationService : IRegistrationService
{
    private const string ClientRoot = @"Software\Clients\StartMenuInternet\ChromeSwitch";
    private const string ProgIdRoot = @"Software\Classes\ChromeSwitchURL";
    private const string CompanionProtocolRoot = @"Software\Classes\chromeswitch";
    private const string RegisteredApplications = @"Software\RegisteredApplications";
    private const string CapabilityReference = @"Software\Clients\StartMenuInternet\ChromeSwitch\Capabilities";
    private const string ApplicationDescription = "在本机 Chrome Profile 或其他浏览器之间分流 http/https 链接";

    private static readonly string[] CompanionProtocolCleanupKeys =
    [
        CompanionProtocolRoot + @"\shell\open\command",
        CompanionProtocolRoot + @"\shell\open",
        CompanionProtocolRoot + @"\shell",
        CompanionProtocolRoot + @"\DefaultIcon",
        CompanionProtocolRoot,
    ];

    private static readonly string[] ClientCleanupKeys =
    [
        ClientRoot + @"\Capabilities\URLAssociations",
        ClientRoot + @"\Capabilities",
        ClientRoot + @"\shell\open\command",
        ClientRoot + @"\shell\open",
        ClientRoot + @"\shell",
        ClientRoot + @"\DefaultIcon",
        ClientRoot,
    ];

    private static readonly string[] ProgIdCleanupKeys =
    [
        ProgIdRoot + @"\shell\open\command",
        ProgIdRoot + @"\shell\open",
        ProgIdRoot + @"\shell",
        ProgIdRoot + @"\DefaultIcon",
        ProgIdRoot,
    ];

    private readonly IRegistryBackend _registry;
    private readonly LocalPathValidator _pathValidator;
    private readonly IPortablePathProvider _pathProvider;

    public WindowsRegistrationService()
        : this(
            new WindowsRegistryBackend(),
            new PhysicalLocalFileSystem(),
            new PortablePathProvider())
    {
    }

    internal WindowsRegistrationService(
        IRegistryBackend registry,
        ILocalFileSystem fileSystem,
        IPortablePathProvider pathProvider)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _pathValidator = new LocalPathValidator(fileSystem ??
            throw new ArgumentNullException(nameof(fileSystem)));
        _pathProvider = pathProvider ?? throw new ArgumentNullException(nameof(pathProvider));
    }

    public OperationResult<RegistrationSummary> Register(string currentExecutablePath)
    {
        if (!TryValidateCurrentExecutable(currentExecutablePath))
        {
            return Failure("REG_PATH", "当前程序路径无效，不能注册。");
        }

        try
        {
            if (HasIdentityConflict(ClientRoot) || HasIdentityConflict(ProgIdRoot))
            {
                return Failure("REG_CONFLICT", "注册位置存在其他应用的身份信息，已停止覆盖。");
            }

            var journal = new RegistryChangeJournal(_registry);
            var changed = false;
            try
            {
                foreach (var operation in BuildOperations(currentExecutablePath))
                {
                    EnsureKey(
                        operation.Path,
                        journal,
                        trackCreated: operation.Path != RegisteredApplications);
                    if (SetStringIfDifferent(operation.Path, operation.ValueName, operation.Data, journal))
                    {
                        changed = true;
                    }
                }

                return OperationResult<RegistrationSummary>.Success(new RegistrationSummary(
                    changed,
                    "浏览器候选已登记，请在 Windows 默认应用设置中选择 ChromeSwitch。"));
            }
            catch (Exception exception) when (IsRegistryException(exception))
            {
                var rollbackErrors = journal.Rollback();
                return rollbackErrors.Count > 0
                    ? Failure("REG_ROLLBACK_FAILED", "注册未完整完成，且部分回滚失败，请再次注册或清理。")
                    : Failure("REG_FAILED", "注册失败，已恢复本次修改。");
            }
        }
        catch (Exception exception) when (IsRegistryException(exception))
        {
            return Failure("REG_READ_FAILED", "读取注册信息失败，未执行写入。");
        }
    }

    public RegistrationStatus GetStatus(string currentExecutablePath)
    {
        if (!TryValidateCurrentExecutable(currentExecutablePath))
        {
            return new RegistrationStatus(RegistrationState.ReadFailed, "当前程序路径无效。");
        }

        try
        {
            if (HasIdentityConflict(ClientRoot) || HasIdentityConflict(ProgIdRoot))
            {
                return new RegistrationStatus(
                    RegistrationState.IncompleteOrConflict,
                    "注册身份信息与其他应用冲突。");
            }

            var states = BuildOperations(currentExecutablePath)
                .Select(operation => new RequiredState(
                    operation,
                    ReadValue(operation.Path, operation.ValueName)))
                .ToArray();
            if (states.All(state => !state.Exists))
            {
                return new RegistrationStatus(RegistrationState.NotRegistered, "尚未注册。");
            }

            if (states.Where(state => !state.IsPathValue)
                .Any(state => !state.Exists || !state.HasExpectedValue))
            {
                return Incomplete("注册信息不完整或关联目标错误。");
            }

            var pathStates = states.Where(state => state.IsPathValue).ToArray();
            var registeredPaths = new List<string>();
            foreach (var state in pathStates)
            {
                if (!state.Exists ||
                    state.Text is null ||
                    !TryGetRegisteredExecutablePath(state.Operation, state.Text, out var registeredPath))
                {
                    return Incomplete("注册的程序路径信息不完整或格式错误。");
                }

                registeredPaths.Add(registeredPath);
            }

            if (registeredPaths.Any(path =>
                    !string.Equals(path, registeredPaths[0], StringComparison.OrdinalIgnoreCase)))
            {
                return Incomplete("不同注册值指向了不一致的程序路径。");
            }

            var samePath = string.Equals(
                registeredPaths[0],
                Path.GetFullPath(currentExecutablePath),
                StringComparison.OrdinalIgnoreCase);
            return samePath
                ? new RegistrationStatus(RegistrationState.RegisteredCurrent, "浏览器候选已注册。")
                : new RegistrationStatus(
                    RegistrationState.RegisteredDifferentPath,
                    "程序位置已变化，请重新注册");
        }
        catch (Exception exception) when (IsRegistryException(exception))
        {
            return new RegistrationStatus(
                RegistrationState.ReadFailed,
                "读取注册信息失败，请检查当前用户注册表访问权限。");
        }
    }

    public OperationResult<RegistrationSummary> Cleanup()
    {
        var journal = new RegistryChangeJournal(_registry);
        var changed = false;
        var retainedUnknownData = false;
        try
        {
            var registeredApplication = ReadValue(RegisteredApplications, "ChromeSwitch");
            if (registeredApplication.Exists &&
                registeredApplication.IsString &&
                registeredApplication.Text == CapabilityReference)
            {
                changed |= DeleteValue(RegisteredApplications, "ChromeSwitch", journal);
            }
            else if (registeredApplication.Exists)
            {
                retainedUnknownData = true;
            }

            var clientCanCleanup = !HasIdentityConflict(ClientRoot) && HasOwnIdentity(ClientRoot);
            var progIdCanCleanup = !HasIdentityConflict(ProgIdRoot) && HasOwnIdentity(ProgIdRoot);
            retainedUnknownData |= (BranchExists(ClientRoot) && !clientCanCleanup) ||
                                   (BranchExists(ProgIdRoot) && !progIdCanCleanup);
            if (clientCanCleanup)
            {
                changed |= CleanupBranch(ClientRoot, ClientCleanupKeys, journal, ref retainedUnknownData);
            }

            if (progIdCanCleanup)
            {
                changed |= CleanupBranch(ProgIdRoot, ProgIdCleanupKeys, journal, ref retainedUnknownData);
            }

            var protocolCanCleanup = !IsIdentityConflict(CompanionProtocolRoot, null, "URL:ChromeSwitch Companion Protocol") &&
                                     HasOwnIdentityValue(CompanionProtocolRoot, null, "URL:ChromeSwitch Companion Protocol");
            if (protocolCanCleanup)
            {
                changed |= CleanupBranch(CompanionProtocolRoot, CompanionProtocolCleanupKeys, journal, ref retainedUnknownData);
            }

            var nativeRemoved = RemoveNative(journal);
            changed |= nativeRemoved;
            var guidance = "请在 Windows 默认应用里重新选择 Chrome 或其他浏览器。";
            if (nativeRemoved)
            {
                try { RemoveNativeFiles(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                { guidance += "本机连接文件清理不完整。"; }
            }
            if (retainedUnknownData)
            {
                guidance = "存在非本程序数据，未删除。" + guidance;
            }

            return OperationResult<RegistrationSummary>.Success(
                new RegistrationSummary(changed, guidance));
        }
        catch (Exception exception) when (IsRegistryException(exception))
        {
            var rollbackErrors = journal.Rollback();
            return rollbackErrors.Count > 0
                ? Failure("REG_CLEANUP_ROLLBACK_FAILED", "清理失败，且部分回滚失败，请重试。")
                : Failure("REG_CLEANUP_FAILED", "清理失败，已尽力恢复本次删除。");
        }
    }

    private const string NativeRoot = @"Software\Google\Chrome\NativeMessagingHosts\" + NativeBridge.Name;
    private string HostFile(string name) => Path.Combine(Path.GetDirectoryName(_pathProvider.ExecutablePath)!, name);

    private string HostManifest => JsonSerializer.Serialize(new
    {
        name = NativeBridge.Name,
        description = "ChromeSwitch",
        path = _pathProvider.ExecutablePath,
        type = "stdio",
        allowed_origins = new[] { NativeBridge.Origin }
    });

    internal bool NativeRegistered()
    {
        try
        {
            return ReadValue(NativeRoot, null).Text == HostFile(NativeBridge.Manifest) &&
                File.ReadAllText(HostFile(NativeBridge.Manifest)) == HostManifest &&
                File.ReadAllText(HostFile(NativeBridge.Marker)) == NativeBridge.Page;
        }
        catch (Exception e) when (IsRegistryException(e) || e is IOException) { return false; }
    }

    internal OperationResult<RegistrationSummary> RegisterNative()
    {
        var journal = new RegistryChangeJournal(_registry);
        var created = new List<string>();
        try
        {
            if (!TryValidateCurrentExecutable(_pathProvider.ExecutablePath))
                return Failure("REG_PATH", "无法验证本机程序路径。");
            var path = HostFile(NativeBridge.Manifest);
            var old = ReadValue(NativeRoot, null);
            if (old.Exists && old.Text != path)
                return Failure("REG_CONFLICT", "已有其他位置的本机连接，请先从原位置清理注册。");
            void CreateOwned(string file, string text)
            {
                if (File.Exists(file) && File.ReadAllText(file) == text) return;
                using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                created.Add(file);
                using var writer = new StreamWriter(stream);
                writer.Write(text);
            }
            CreateOwned(path, HostManifest);
            CreateOwned(HostFile(NativeBridge.Marker), NativeBridge.Page);
            if (!BranchExists(NativeRoot))
            {
                _registry.CreateKey(RegistryHive.CurrentUser, RegistryView.Default, NativeRoot).Dispose();
                journal.RecordKeyCreated(Location(NativeRoot));
            }
            SetStringIfDifferent(NativeRoot, null, path, journal);
            if (!NativeRegistered()) throw new IOException();
            return OperationResult<RegistrationSummary>.Success(new(true, "本机连接已注册。"));
        }
        catch (Exception e) when (IsRegistryException(e) || e is IOException)
        {
            journal.Rollback();
            foreach (var file in created)
            {
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return Failure("REG_NATIVE", "本机连接注册失败，请检查目录权限和同名文件。");
        }
    }

    private bool RemoveNative(RegistryChangeJournal journal)
    {
        var path = HostFile(NativeBridge.Manifest);
        if (ReadValue(NativeRoot, null).Text != path) return false;
        DeleteValue(NativeRoot, null, journal);
        using var key = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, NativeRoot, writable: false);
        if (key != null && key.GetValueNames().Length == 0 && key.GetSubKeyNames().Length == 0)
        {
            journal.RecordKeyDeleted(Location(NativeRoot));
            _registry.DeleteKey(RegistryHive.CurrentUser, RegistryView.Default, NativeRoot);
        }
        return true;
    }

    private void RemoveNativeFiles()
    {
        foreach (var (file, expected) in new[] { (NativeBridge.Manifest, HostManifest), (NativeBridge.Marker, NativeBridge.Page) })
        {
            var path = HostFile(file);
            if (File.Exists(path) && File.ReadAllText(path) == expected) File.Delete(path);
        }
    }

    internal bool IsProtocolRegistered(string currentExecutablePath)
    {
        if (!TryValidateCurrentExecutable(currentExecutablePath))
        {
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(currentExecutablePath);
            var expectedCommand = $"\"{fullPath}\" --single-argument %1";
            return HasOwnIdentityValue(CompanionProtocolRoot, null, "URL:ChromeSwitch Companion Protocol") &&
                   ReadValue(CompanionProtocolRoot, "URL Protocol") is { Exists: true, IsString: true } &&
                   ReadValue(CompanionProtocolRoot + @"\shell\open\command", null) is { Exists: true, IsString: true, Text: var cmd } &&
                   string.Equals(cmd, expectedCommand, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (IsRegistryException(exception))
        {
            return false;
        }
    }

    internal OperationResult<RegistrationSummary> RegisterProtocol(string currentExecutablePath)
    {
        if (!TryValidateCurrentExecutable(currentExecutablePath))
        {
            return Failure("REG_PATH", "当前程序路径无效，不能注册扩展协议。");
        }

        try
        {
            if (IsIdentityConflict(CompanionProtocolRoot, null, "URL:ChromeSwitch Companion Protocol"))
            {
                return Failure("REG_CONFLICT", "chromeswitch:// 协议键已被其他程序占用，已停止覆盖。");
            }

            var journal = new RegistryChangeJournal(_registry);
            var changed = false;
            try
            {
                foreach (var operation in BuildProtocolOperations(currentExecutablePath))
                {
                    EnsureKey(operation.Path, journal, trackCreated: true);
                    changed |= SetStringIfDifferent(operation.Path, operation.ValueName, operation.Data, journal);
                }

                return OperationResult<RegistrationSummary>.Success(new RegistrationSummary(
                    changed,
                    "已注册 chromeswitch:// 浏览器扩展协议（仅弹出选号窗，不会静默跳转）。"));
            }
            catch (Exception exception) when (IsRegistryException(exception))
            {
                var rollbackErrors = journal.Rollback();
                return rollbackErrors.Count > 0
                    ? Failure("REG_ROLLBACK_FAILED", "扩展协议注册失败，且部分回滚失败。")
                    : Failure("REG_FAILED", "扩展协议注册失败，已恢复本次修改。");
            }
        }
        catch (Exception exception) when (IsRegistryException(exception))
        {
            return Failure("REG_READ_FAILED", "读取注册信息失败，未执行写入。");
        }
    }

    internal OperationResult<RegistrationSummary> CleanupProtocol()
    {
        var journal = new RegistryChangeJournal(_registry);
        var changed = false;
        var retainedUnknownData = false;
        try
        {
            if (HasOwnIdentityValue(CompanionProtocolRoot, null, "URL:ChromeSwitch Companion Protocol"))
            {
                changed |= CleanupBranch(CompanionProtocolRoot, CompanionProtocolCleanupKeys, journal, ref retainedUnknownData);
            }

            return OperationResult<RegistrationSummary>.Success(new RegistrationSummary(
                changed,
                retainedUnknownData ? "已清理自有扩展协议项，保留非本程序数据。" : "已卸载 chromeswitch:// 扩展协议。"));
        }
        catch (Exception exception) when (IsRegistryException(exception))
        {
            _ = journal.Rollback();
            return Failure("REG_CLEANUP_FAILED", "扩展协议清理失败，已尽力恢复。");
        }
    }

    private bool CleanupBranch(
        string root,
        IReadOnlyList<string> cleanupKeys,
        RegistryChangeJournal journal,
        ref bool retainedUnknownData)
    {
        var changed = false;
        var ops = root == CompanionProtocolRoot
            ? BuildProtocolOperations(@"C:\ChromeSwitch.exe")
            : BuildOperations(@"C:\ChromeSwitch.exe");
        foreach (var operation in ops
            .Where(operation => operation.Path == root ||
                                operation.Path.StartsWith(root + "\\", StringComparison.Ordinal)))
        {
            changed |= DeleteValue(operation.Path, operation.ValueName, journal);
        }

        foreach (var path in cleanupKeys)
        {
            using var key = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, path, writable: false);
            if (key is null)
            {
                continue;
            }

            if (key.GetValueNames().Length != 0 || key.GetSubKeyNames().Length != 0)
            {
                retainedUnknownData = true;
                continue;
            }

            journal.RecordKeyDeleted(Location(path));
            _registry.DeleteKey(RegistryHive.CurrentUser, RegistryView.Default, path);
            changed = true;
        }

        return changed;
    }

    private bool SetStringIfDifferent(
        string path,
        string? valueName,
        string expected,
        RegistryChangeJournal journal)
    {
        using (var key = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, path, writable: false))
        {
            if (key is not null &&
                key.TryGetValue(valueName, out var existing) &&
                existing.Kind == RegistryValueKind.String &&
                existing.Data is string text &&
                text == expected)
            {
                return false;
            }
        }

        journal.CaptureValue(Location(path), valueName);
        using var writable = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, path, writable: true)
            ?? throw new IOException("无法打开待写入注册键。");
        writable.SetValue(valueName, expected, RegistryValueKind.String);
        return true;
    }

    private bool DeleteValue(
        string path,
        string? valueName,
        RegistryChangeJournal journal)
    {
        using (var key = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, path, writable: false))
        {
            if (key is null || !key.TryGetValue(valueName, out _))
            {
                return false;
            }
        }

        journal.CaptureValue(Location(path), valueName);
        using var writable = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, path, writable: true)
            ?? throw new IOException("无法打开待清理注册键。");
        writable.DeleteValue(valueName);
        return true;
    }

    private void EnsureKey(string path, RegistryChangeJournal journal, bool trackCreated)
    {
        var current = string.Empty;
        foreach (var segment in path.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Length == 0 ? segment : current + "\\" + segment;
            using var existing = _registry.OpenKey(
                RegistryHive.CurrentUser,
                RegistryView.Default,
                current,
                writable: false);
            if (existing is not null)
            {
                continue;
            }

            var ownKey = string.Equals(current, ClientRoot, StringComparison.OrdinalIgnoreCase) ||
                         current.StartsWith(ClientRoot + "\\", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(current, ProgIdRoot, StringComparison.OrdinalIgnoreCase) ||
                         current.StartsWith(ProgIdRoot + "\\", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(current, CompanionProtocolRoot, StringComparison.OrdinalIgnoreCase) ||
                         current.StartsWith(CompanionProtocolRoot + "\\", StringComparison.OrdinalIgnoreCase);
            if (!ownKey)
            {
                throw new IOException("注册所需的标准父键不存在，已按白名单限制停止。");
            }

            _registry.CreateKey(RegistryHive.CurrentUser, RegistryView.Default, current).Dispose();
            if (trackCreated)
            {
                journal.RecordKeyCreated(Location(current));
            }
        }
    }

    private bool HasIdentityConflict(string root)
    {
        if (root == ClientRoot)
        {
            return IsIdentityConflict(ClientRoot, null, "ChromeSwitch") ||
                   IsIdentityConflict(
                       ClientRoot + @"\Capabilities",
                       "ApplicationName",
                       "ChromeSwitch");
        }

        return IsIdentityConflict(ProgIdRoot, null, "ChromeSwitch URL");
    }

    private bool HasOwnIdentity(string root)
    {
        if (root == ClientRoot)
        {
            return HasOwnIdentityValue(ClientRoot, null, "ChromeSwitch") ||
                   HasOwnIdentityValue(
                       ClientRoot + @"\Capabilities",
                       "ApplicationName",
                       "ChromeSwitch");
        }

        return HasOwnIdentityValue(ProgIdRoot, null, "ChromeSwitch URL");
    }

    private bool HasOwnIdentityValue(string path, string? valueName, string expected)
    {
        using var key = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, path, writable: false);
        return key is not null &&
               key.TryGetValue(valueName, out var value) &&
               value.Kind == RegistryValueKind.String &&
               value.Data is string text &&
               text == expected;
    }

    private bool BranchExists(string root)
    {
        using var key = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, root, writable: false);
        return key is not null;
    }

    private bool IsIdentityConflict(string path, string? valueName, string expected)
    {
        using var key = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, path, writable: false);
        if (key is null || !key.TryGetValue(valueName, out var value))
        {
            return false;
        }

        return value.Kind != RegistryValueKind.String ||
               value.Data is not string text ||
               text != expected;
    }

    private RequiredValue ReadValue(string path, string? valueName)
    {
        using var key = _registry.OpenKey(RegistryHive.CurrentUser, RegistryView.Default, path, writable: false);
        if (key is null || !key.TryGetValue(valueName, out var value))
        {
            return new RequiredValue(false, false, null);
        }

        var text = value.Kind == RegistryValueKind.String ? value.Data as string : null;
        return new RequiredValue(true, text is not null, text);
    }

    private bool TryValidateCurrentExecutable(string currentExecutablePath)
    {
        try
        {
            return _pathValidator.TryGetLocalExecutable(currentExecutablePath, out var fullPath) &&
                   string.Equals(
                       fullPath,
                       Path.GetFullPath(_pathProvider.ExecutablePath),
                       StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (IsRegistryException(exception))
        {
            return false;
        }
    }

    private static IReadOnlyList<RegistryOperation> BuildOperations(string executablePath)
    {
        var fullPath = Path.GetFullPath(executablePath);
        var icon = $"\"{fullPath}\",0";
        var command = $"\"{fullPath}\" --single-argument %1";
        return
        [
            new RegistryOperation(ClientRoot, null, "ChromeSwitch", false),
            new RegistryOperation(ClientRoot + @"\DefaultIcon", null, icon, true),
            new RegistryOperation(ClientRoot + @"\Capabilities", "ApplicationName", "ChromeSwitch", false),
            new RegistryOperation(ClientRoot + @"\Capabilities", "ApplicationDescription", ApplicationDescription, false),
            new RegistryOperation(ClientRoot + @"\Capabilities", "ApplicationIcon", icon, true),
            new RegistryOperation(ClientRoot + @"\Capabilities\URLAssociations", "http", "ChromeSwitchURL", false),
            new RegistryOperation(ClientRoot + @"\Capabilities\URLAssociations", "https", "ChromeSwitchURL", false),
            new RegistryOperation(ClientRoot + @"\shell\open\command", null, command, true),
            new RegistryOperation(ProgIdRoot, null, "ChromeSwitch URL", false),
            new RegistryOperation(ProgIdRoot, "URL Protocol", string.Empty, false),
            new RegistryOperation(ProgIdRoot + @"\DefaultIcon", null, icon, true),
            new RegistryOperation(ProgIdRoot + @"\shell\open\command", null, command, true),
            new RegistryOperation(RegisteredApplications, "ChromeSwitch", CapabilityReference, false),
        ];
    }

    private static IReadOnlyList<RegistryOperation> BuildProtocolOperations(string executablePath)
    {
        var fullPath = Path.GetFullPath(executablePath);
        var icon = $"\"{fullPath}\",0";
        var command = $"\"{fullPath}\" --single-argument %1";
        return
        [
            new RegistryOperation(CompanionProtocolRoot, null, "URL:ChromeSwitch Companion Protocol", false),
            new RegistryOperation(CompanionProtocolRoot, "URL Protocol", string.Empty, false),
            new RegistryOperation(CompanionProtocolRoot + @"\DefaultIcon", null, icon, true),
            new RegistryOperation(CompanionProtocolRoot + @"\shell\open\command", null, command, true),
        ];
    }

    private static bool TryGetRegisteredExecutablePath(
        RegistryOperation operation,
        string text,
        out string executablePath)
    {
        executablePath = string.Empty;
        var isIcon = operation.ValueName == "ApplicationIcon" ||
                     operation.Path.EndsWith("DefaultIcon", StringComparison.Ordinal);
        var suffix = isIcon ? "\",0" : "\" --single-argument %1";
        if (!text.StartsWith("\"", StringComparison.Ordinal) ||
            !text.EndsWith(suffix, StringComparison.Ordinal) ||
            text.Length <= suffix.Length + 1)
        {
            return false;
        }

        var candidate = text[1..^suffix.Length];
        if (candidate.Length == 0 || candidate.Contains('"'))
        {
            return false;
        }

        return LocalPathValidator.TryNormalizeLocalPath(candidate, out executablePath) &&
               executablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    private static RegistrationStatus Incomplete(string message)
    {
        return new RegistrationStatus(RegistrationState.IncompleteOrConflict, message);
    }

    private static RegistryLocation Location(string path)
    {
        return new RegistryLocation(RegistryHive.CurrentUser, RegistryView.Default, path);
    }

    private static OperationResult<RegistrationSummary> Failure(string code, string message)
    {
        return OperationResult<RegistrationSummary>.Failure(new UserError(code, message));
    }

    private static bool IsRegistryException(Exception exception)
    {
        return exception is IOException or
            UnauthorizedAccessException or
            SecurityException or
            InvalidOperationException or
            ArgumentException or
            ExternalException;
    }

    private sealed record RegistryOperation(
        string Path,
        string? ValueName,
        string Data,
        bool IsPathValue);

    private sealed record RequiredValue(
        bool Exists,
        bool IsString,
        string? Text);

    private sealed record RequiredState(
        RegistryOperation Operation,
        RequiredValue Value)
    {
        public bool Exists => Value.Exists;

        public bool IsPathValue => Operation.IsPathValue;

        public string? Text => Value.Text;

        public bool HasExpectedValue => Value.IsString && Value.Text == Operation.Data;
    }
}

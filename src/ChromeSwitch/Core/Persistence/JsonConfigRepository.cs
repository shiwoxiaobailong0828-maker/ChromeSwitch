using System.IO;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Persistence;

public sealed class JsonConfigRepository : IConfigRepository, IScopedConfigRepository, IAppSettingsRepository
{
    private readonly string _path;
    private readonly JsonContractSerializer _serializer;
    private readonly CrossProcessFileLock _lock;
    private readonly AtomicJsonFileStore _store;

    public JsonConfigRepository(
        IPortablePathProvider pathProvider,
        IHostNameNormalizer hostNameNormalizer)
        : this(
            (pathProvider ?? throw new ArgumentNullException(nameof(pathProvider))).ConfigPath,
            hostNameNormalizer)
    {
    }

    internal JsonConfigRepository(
        string path,
        IHostNameNormalizer hostNameNormalizer,
        IAtomicFileSystem? fileSystem = null)
    {
        _path = Path.GetFullPath(path);
        _serializer = new JsonContractSerializer(hostNameNormalizer);
        _lock = new CrossProcessFileLock(_path);
        _store = fileSystem is null
            ? new AtomicJsonFileStore(_path)
            : new AtomicJsonFileStore(_path, fileSystem);
    }

    public Task<ConfigReadResult> LoadAsync(CancellationToken cancellationToken)
    {
        return Task.Run(() => _serializer.ReadConfig(_path).Result, cancellationToken);
    }

    public async Task<OperationResult<AppConfig>> SaveChromePreferencesAsync(
        ChromeDisplayPreferences preferences,
        CancellationToken cancellationToken)
    {
        ChromeDisplayPreferences normalized;
        try
        {
            normalized = _serializer.NormalizePreferences(preferences);
        }
        catch (InvalidDataException)
        {
            return Failure("CONFIG_ID", "Chrome 账号显示偏好包含无效 ID，尚未保存。");
        }

        return await Task.Run(
            () => _lock.Run(() => SaveChromeCore(normalized, null)),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<AppConfig>> SaveOtherBrowserPreferencesAsync(
        OtherBrowserDisplayPreferences preferences,
        CancellationToken cancellationToken)
    {
        OtherBrowserDisplayPreferences normalized;
        try
        {
            normalized = _serializer.NormalizePreferences(preferences);
        }
        catch (InvalidDataException)
        {
            return Failure("CONFIG_ID", "其他浏览器显示偏好包含无效 ID，尚未保存。");
        }

        return await Task.Run(
            () => _lock.Run(() => SaveOtherBrowsersCore(normalized, null)),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<AppConfig>> SaveChromePreferencesAsync(
        ChromeDisplayPreferences preferences,
        IReadOnlyCollection<string> discoveredIds,
        CancellationToken cancellationToken)
    {
        ChromeDisplayPreferences normalized;
        try
        {
            normalized = _serializer.NormalizePreferences(preferences);
            ValidateDiscoveredIds(discoveredIds);
        }
        catch (InvalidDataException)
        {
            return Failure("CONFIG_ID", "Chrome 账号显示偏好或发现集合包含无效 ID，尚未保存。");
        }

        var discovered = new HashSet<string>(discoveredIds, StringComparer.OrdinalIgnoreCase);
        return await Task.Run(
            () => _lock.Run(() => SaveChromeCore(normalized, discovered)),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<AppConfig>> SaveOtherBrowserPreferencesAsync(
        OtherBrowserDisplayPreferences preferences,
        IReadOnlyCollection<string> discoveredIds,
        CancellationToken cancellationToken)
    {
        OtherBrowserDisplayPreferences normalized;
        try
        {
            normalized = _serializer.NormalizePreferences(preferences);
            ValidateDiscoveredIds(discoveredIds);
        }
        catch (InvalidDataException)
        {
            return Failure("CONFIG_ID", "其他浏览器显示偏好或发现集合包含无效 ID，尚未保存。");
        }

        var discovered = new HashSet<string>(discoveredIds, StringComparer.OrdinalIgnoreCase);
        return await Task.Run(
            () => _lock.Run(() => SaveOtherBrowsersCore(normalized, discovered)),
            cancellationToken).ConfigureAwait(false);
    }

    internal Task<OperationResult<AppConfig>> SaveDualAsync(DualSettings dual)
    {
        if (dual.Validate() is { } error) return Task.FromResult(Failure("CONFIG_DUAL", error));
        return Task.Run(() => _lock.Run(() => SaveSettingCore(
            doc => _serializer.MergeDual(doc, dual),
            cfg => (cfg.Dual with { Favorites = dual.Favorites }) == dual &&
                   cfg.Dual.Favorites.SequenceEqual(dual.Favorites)
                ? null : new UserError("JSON_VERIFY", "双账号设置未完整写入。"))));
    }

    public async Task<OperationResult<AppConfig>> SaveThemeAsync(
        string? theme,
        CancellationToken cancellationToken)
    {
        return await Task.Run(
            () => _lock.Run(() => SaveSettingCore(
                doc => _serializer.MergeTheme(doc, theme),
                cfg => cfg.Theme == AppConfig.NormalizeTheme(theme)
                    ? null
                    : new UserError("JSON_VERIFY", "config.json 未包含本次外观主题设置。"))),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<AppConfig>> SaveStripTrackingAsync(
        bool enabled,
        CancellationToken cancellationToken)
    {
        return await Task.Run(
            () => _lock.Run(() => SaveSettingCore(
                doc => _serializer.MergeStripTracking(doc, enabled),
                cfg => cfg.StripTrackingParameters == enabled
                    ? null
                    : new UserError("JSON_VERIFY", "config.json 未包含本次参数净化设置。"))),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<AppConfig>> SaveAutoSaveAsync(
        bool enabled,
        CancellationToken cancellationToken)
    {
        return await Task.Run(
            () => _lock.Run(() => SaveSettingCore(
                doc => _serializer.MergeAutoSave(doc, enabled),
                cfg => cfg.AutoSavePreferences == enabled
                    ? null
                    : new UserError("JSON_VERIFY", "config.json 未包含本次自动保存设置。"))),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<AppConfig>> SaveSourceAppRulesAsync(
        IReadOnlyList<SourceAppRule> rules,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var sanitized = new List<SourceAppRule>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            var processName = SourceAppRule.NormalizeProcessName(rule.ProcessName);
            if (string.IsNullOrWhiteSpace(processName) ||
                !Enum.IsDefined(rule.Target.Kind) ||
                !TargetIdValidator.IsValid(rule.Target.Id) ||
                !Enum.IsDefined(rule.Action))
            {
                return Failure("CONFIG_SOURCE_APPS", "来源应用规则包含无效进程名或目标，尚未保存。");
            }

            if (seen.Add(processName))
            {
                sanitized.Add(new SourceAppRule(processName, rule.Target, rule.Action));
            }
        }

        return await Task.Run(
            () => _lock.Run(() => SaveSettingCore(
                doc => _serializer.MergeSourceAppRules(doc, sanitized),
                cfg => cfg.SourceAppRules.SequenceEqual(sanitized)
                    ? null
                    : new UserError("JSON_VERIFY", "config.json 未包含本次来源应用规则。"))),
            cancellationToken).ConfigureAwait(false);
    }

    private OperationResult<AppConfig> SaveSettingCore(
        Func<ConfigDocument, System.Text.Json.Nodes.JsonObject> merge,
        Func<AppConfig, UserError?> verify)
    {
        var latest = _serializer.ReadConfig(_path);
        if (latest.Result.FatalError is not null)
        {
            return Failure(latest.Result.FatalError);
        }

        var merged = merge(latest);
        var validation = _serializer.ValidateConfig(merged);
        if (validation.FatalError is not null)
        {
            return Failure(validation.FatalError);
        }

        var write = _store.Write(merged, () =>
        {
            var current = _serializer.ReadConfig(_path).Result;
            return current.FatalError ?? verify(current.Config);
        });
        if (!write.IsSuccess)
        {
            return Failure(write.Error!);
        }

        var saved = _serializer.ReadConfig(_path).Result;
        return saved.FatalError is null
            ? OperationResult<AppConfig>.Success(saved.Config)
            : Failure(saved.FatalError);
    }

    private OperationResult<AppConfig> SaveChromeCore(
        ChromeDisplayPreferences preferences,
        HashSet<string>? discoveredIds)
    {
        var latest = _serializer.ReadConfig(_path);
        if (latest.Result.FatalError is not null)
        {
            return Failure(latest.Result.FatalError);
        }

        if (discoveredIds is not null)
        {
            var scoped = MergeScoped(
                latest.Result.Config.ChromeProfiles.Order,
                latest.Result.Config.ChromeProfiles.Hidden,
                preferences.Order,
                preferences.Hidden,
                discoveredIds);
            preferences = new ChromeDisplayPreferences(scoped.Order, scoped.Hidden);
        }

        var merged = _serializer.MergeChromePreferences(latest, preferences);
        var validation = _serializer.ValidateConfig(merged);
        if (validation.FatalError is not null)
        {
            return Failure(validation.FatalError);
        }

        var write = _store.Write(merged, () => VerifyChromePreferences(preferences));
        if (!write.IsSuccess)
        {
            return Failure(write.Error!);
        }

        var saved = _serializer.ReadConfig(_path).Result;
        return saved.FatalError is null
            ? OperationResult<AppConfig>.Success(saved.Config)
            : Failure(saved.FatalError);
    }

    private OperationResult<AppConfig> SaveOtherBrowsersCore(
        OtherBrowserDisplayPreferences preferences,
        HashSet<string>? discoveredIds)
    {
        var latest = _serializer.ReadConfig(_path);
        if (latest.Result.FatalError is not null)
        {
            return Failure(latest.Result.FatalError);
        }

        if (discoveredIds is not null)
        {
            var scoped = MergeScoped(
                latest.Result.Config.OtherBrowsers.Order,
                latest.Result.Config.OtherBrowsers.Hidden,
                preferences.Order,
                preferences.Hidden,
                discoveredIds);
            preferences = new OtherBrowserDisplayPreferences(scoped.Order, scoped.Hidden);
        }

        var merged = _serializer.MergeOtherBrowserPreferences(latest, preferences);
        var validation = _serializer.ValidateConfig(merged);
        if (validation.FatalError is not null)
        {
            return Failure(validation.FatalError);
        }

        var write = _store.Write(merged, () => VerifyOtherBrowserPreferences(preferences));
        if (!write.IsSuccess)
        {
            return Failure(write.Error!);
        }

        var saved = _serializer.ReadConfig(_path).Result;
        return saved.FatalError is null
            ? OperationResult<AppConfig>.Success(saved.Config)
            : Failure(saved.FatalError);
    }

    private static (IReadOnlyList<string> Order, IReadOnlyList<string> Hidden) MergeScoped(
        IEnumerable<string> latestOrder,
        IEnumerable<string> latestHidden,
        IEnumerable<string> submittedOrder,
        IEnumerable<string> submittedHidden,
        HashSet<string> discoveredIds)
    {
        var order = submittedOrder.Where(discoveredIds.Contains)
            .Concat(latestOrder.Where(id => !discoveredIds.Contains(id)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var hidden = submittedHidden.Where(discoveredIds.Contains)
            .Concat(latestHidden.Where(id => !discoveredIds.Contains(id)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return (order, hidden);
    }

    private static void ValidateDiscoveredIds(IReadOnlyCollection<string> discoveredIds)
    {
        ArgumentNullException.ThrowIfNull(discoveredIds);
        if (discoveredIds.Any(id => !TargetIdValidator.IsValid(id)))
        {
            throw new InvalidDataException("发现集合包含无效 ID。");
        }
    }

    private UserError? VerifyChromePreferences(ChromeDisplayPreferences preferences)
    {
        var current = _serializer.ReadConfig(_path).Result;
        if (current.FatalError is not null)
        {
            return current.FatalError;
        }

        return SequenceEqual(current.Config.ChromeProfiles.Order, preferences.Order) &&
               SequenceEqual(current.Config.ChromeProfiles.Hidden, preferences.Hidden)
            ? null
            : new UserError("JSON_VERIFY", "config.json 未包含本次 Chrome 显示偏好。");
    }

    private UserError? VerifyOtherBrowserPreferences(OtherBrowserDisplayPreferences preferences)
    {
        var current = _serializer.ReadConfig(_path).Result;
        if (current.FatalError is not null)
        {
            return current.FatalError;
        }

        return SequenceEqual(current.Config.OtherBrowsers.Order, preferences.Order) &&
               SequenceEqual(current.Config.OtherBrowsers.Hidden, preferences.Hidden)
            ? null
            : new UserError("JSON_VERIFY", "config.json 未包含本次其他浏览器显示偏好。");
    }

    private static bool SequenceEqual(IEnumerable<string> actual, IEnumerable<string> expected)
    {
        return actual.SequenceEqual(expected, StringComparer.Ordinal);
    }

    private static OperationResult<AppConfig> Failure(UserError error)
    {
        return OperationResult<AppConfig>.Failure(error);
    }

    private static OperationResult<AppConfig> Failure(string code, string message)
    {
        return Failure(new UserError(code, message));
    }
}

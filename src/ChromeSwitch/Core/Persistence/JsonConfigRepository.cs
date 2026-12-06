using System.IO;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Persistence;

public sealed class JsonConfigRepository : IConfigRepository, IScopedConfigRepository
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

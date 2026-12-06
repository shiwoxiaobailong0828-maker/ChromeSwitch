using System.IO;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Persistence;

public sealed class JsonRuleRepository : IRuleRepository, IRuleRenameRepository
{
    private readonly string _path;
    private readonly JsonContractSerializer _serializer;
    private readonly CrossProcessFileLock _lock;
    private readonly AtomicJsonFileStore _store;

    public JsonRuleRepository(
        IPortablePathProvider pathProvider,
        IHostNameNormalizer hostNameNormalizer)
        : this(
            (pathProvider ?? throw new ArgumentNullException(nameof(pathProvider))).RulesPath,
            hostNameNormalizer)
    {
    }

    internal JsonRuleRepository(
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

    public Task<RuleReadResult> LoadAsync(CancellationToken cancellationToken)
    {
        return Task.Run(
            () => _serializer.ReadRules(_path).Result,
            cancellationToken);
    }

    public async Task<OperationResult<DomainRule>> UpsertAsync(
        string hostText,
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var host = _serializer.NormalizeHost(hostText);
        if (!host.IsSuccess)
        {
            return OperationResult<DomainRule>.Failure(host.Error!);
        }

        if (!Enum.IsDefined(target.Kind) || !TargetIdValidator.IsValid(target.Id))
        {
            return OperationResult<DomainRule>.Failure(new UserError(
                "RULE_TARGET",
                "规则目标类型或逻辑 ID 无效，尚未保存。"));
        }

        var rule = new DomainRule(host.Value!, target);
        return await Task.Run(
            () => _lock.Run(() => UpsertCore(rule)),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<string>> DeleteAsync(
        string hostText,
        CancellationToken cancellationToken)
    {
        var host = _serializer.NormalizeHost(hostText);
        if (!host.IsSuccess)
        {
            return OperationResult<string>.Failure(host.Error!);
        }

        var normalizedHost = host.Value!;
        return await Task.Run(
            () => _lock.Run(() => DeleteCore(normalizedHost)),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<DomainRule>> RenameAsync(
        string originalHost,
        string newHost,
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var original = _serializer.NormalizeHost(originalHost);
        var replacement = _serializer.NormalizeHost(newHost);
        if (!original.IsSuccess)
        {
            return OperationResult<DomainRule>.Failure(original.Error!);
        }

        if (!replacement.IsSuccess)
        {
            return OperationResult<DomainRule>.Failure(replacement.Error!);
        }

        if (!Enum.IsDefined(target.Kind) || !TargetIdValidator.IsValid(target.Id))
        {
            return OperationResult<DomainRule>.Failure(new UserError(
                "RULE_TARGET",
                "规则目标类型或逻辑 ID 无效，尚未保存。"));
        }

        if (original.Value == replacement.Value)
        {
            return await UpsertAsync(replacement.Value!, target, cancellationToken)
                .ConfigureAwait(false);
        }

        return await Task.Run(
            () => _lock.Run(() => RenameCore(original.Value!, replacement.Value!, target)),
            cancellationToken).ConfigureAwait(false);
    }

    private OperationResult<DomainRule> RenameCore(
        string originalHost,
        string newHost,
        OpenTarget target)
    {
        originalHost = _serializer.NormalizeHost(originalHost).Value!;
        newHost = _serializer.NormalizeHost(newHost).Value!;
        if (originalHost == newHost)
        {
            return UpsertCore(new DomainRule(newHost, target));
        }

        var latest = _serializer.ReadRules(_path);
        if (latest.Result.FatalError is not null)
        {
            return OperationResult<DomainRule>.Failure(latest.Result.FatalError);
        }

        var merged = _serializer.MergeRename(latest, originalHost, newHost, target);
        var validation = _serializer.ValidateRules(merged);
        if (validation.FatalError is not null)
        {
            return OperationResult<DomainRule>.Failure(validation.FatalError);
        }

        var expected = new DomainRule(newHost, target);
        var write = _store.Write(merged, () => VerifyRename(originalHost, expected));
        return write.IsSuccess
            ? OperationResult<DomainRule>.Success(expected)
            : OperationResult<DomainRule>.Failure(write.Error!);
    }

    private UserError? VerifyRename(string originalHost, DomainRule expected)
    {
        var current = _serializer.ReadRules(_path);
        if (current.Result.FatalError is not null)
        {
            return current.Result.FatalError;
        }

        if (current.EntryHosts.Any(host => host == originalHost))
        {
            return new UserError("JSON_VERIFY", "rules.json 仍包含改名前的旧主机。");
        }

        return VerifyUpsert(expected);
    }

    private OperationResult<DomainRule> UpsertCore(DomainRule rule)
    {
        var normalizedHost = _serializer.NormalizeHost(rule.Host);
        if (!normalizedHost.IsSuccess)
        {
            return OperationResult<DomainRule>.Failure(normalizedHost.Error!);
        }

        rule = new DomainRule(normalizedHost.Value!, rule.Target);
        var latest = _serializer.ReadRules(_path);
        if (latest.Result.FatalError is not null)
        {
            return OperationResult<DomainRule>.Failure(latest.Result.FatalError);
        }

        var merged = _serializer.MergeUpsert(latest, rule);
        var validation = _serializer.ValidateRules(merged);
        if (validation.FatalError is not null)
        {
            return OperationResult<DomainRule>.Failure(validation.FatalError);
        }

        var write = _store.Write(merged, () => VerifyUpsert(rule));
        return write.IsSuccess
            ? OperationResult<DomainRule>.Success(rule)
            : OperationResult<DomainRule>.Failure(write.Error!);
    }

    private OperationResult<string> DeleteCore(string normalizedHost)
    {
        var normalized = _serializer.NormalizeHost(normalizedHost);
        if (!normalized.IsSuccess)
        {
            return OperationResult<string>.Failure(normalized.Error!);
        }

        normalizedHost = normalized.Value!;
        var latest = _serializer.ReadRules(_path);
        if (latest.Result.FatalError is not null)
        {
            return OperationResult<string>.Failure(latest.Result.FatalError);
        }

        var merged = _serializer.MergeDelete(latest, normalizedHost);
        var validation = _serializer.ValidateRules(merged);
        if (validation.FatalError is not null)
        {
            return OperationResult<string>.Failure(validation.FatalError);
        }

        var write = _store.Write(merged, () => VerifyDelete(normalizedHost));
        return write.IsSuccess
            ? OperationResult<string>.Success(normalizedHost)
            : OperationResult<string>.Failure(write.Error!);
    }

    private UserError? VerifyUpsert(DomainRule expected)
    {
        var current = _serializer.ReadRules(_path);
        if (current.Result.FatalError is not null)
        {
            return current.Result.FatalError;
        }

        var rawMatches = current.EntryHosts.Count(host =>
            string.Equals(host, expected.Host, StringComparison.Ordinal));
        var matches = current.Result.Rules.Where(rule =>
            string.Equals(rule.Host, expected.Host, StringComparison.Ordinal)).ToArray();
        if (rawMatches != 1 || matches.Length != 1)
        {
            return new UserError("JSON_VERIFY", "rules.json 中本次主机规则不唯一。");
        }

        var actual = matches[0].Target;
        return actual.Kind == expected.Target.Kind &&
               string.Equals(actual.Id, expected.Target.Id, StringComparison.Ordinal)
            ? null
            : new UserError("JSON_VERIFY", "rules.json 未包含本次规则目标。");
    }

    private UserError? VerifyDelete(string normalizedHost)
    {
        var current = _serializer.ReadRules(_path);
        if (current.Result.FatalError is not null)
        {
            return current.Result.FatalError;
        }

        return current.EntryHosts.Any(host =>
            string.Equals(host, normalizedHost, StringComparison.Ordinal))
            ? new UserError("JSON_VERIFY", "rules.json 仍包含待删除主机。")
            : null;
    }

}

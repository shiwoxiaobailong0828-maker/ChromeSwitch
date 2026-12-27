using System.IO;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Persistence;

public sealed class JsonRuleRepository :
    IRuleRepository,
    IRuleRenameRepository,
    IRulePatternRepository,
    IRuleImportExportRepository
{
    private readonly string _path;
    private readonly string _configPath;
    private readonly string _executablePath;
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
        _configPath = Path.GetFullPath(pathProvider.ConfigPath);
        _executablePath = Path.GetFullPath(pathProvider.ExecutablePath);
    }

    internal JsonRuleRepository(
        string path,
        IHostNameNormalizer hostNameNormalizer,
        IAtomicFileSystem? fileSystem = null)
    {
        _path = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(_path)!;
        _configPath = Path.Combine(directory, "config.json");
        _executablePath = Path.Combine(directory, "ChromeSwitch.exe");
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

    public async Task<OperationResult<DomainRule>> UpsertPatternAsync(
        string patternText,
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var pattern = _serializer.NormalizePattern(patternText);
        if (!pattern.IsSuccess)
        {
            return OperationResult<DomainRule>.Failure(pattern.Error!);
        }

        if (!Enum.IsDefined(target.Kind) || !TargetIdValidator.IsValid(target.Id))
        {
            return OperationResult<DomainRule>.Failure(new UserError(
                "RULE_TARGET",
                "规则目标类型或逻辑 ID 无效，尚未保存。"));
        }

        var rule = new DomainRule(pattern.Value.Host, target, pattern.Value.PathPrefix);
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

    public async Task<OperationResult<string>> DeletePatternAsync(
        string patternText,
        CancellationToken cancellationToken)
    {
        var pattern = _serializer.NormalizePattern(patternText);
        if (!pattern.IsSuccess)
        {
            return OperationResult<string>.Failure(pattern.Error!);
        }

        var key = JsonContractSerializer.BuildPatternKey(pattern.Value.Host, pattern.Value.PathPrefix);
        return await Task.Run(
            () => _lock.Run(() => DeleteCore(key)),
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

        var newRule = new DomainRule(replacement.Value!, target);
        return await Task.Run(
            () => _lock.Run(() => RenameCore(original.Value!, newRule)),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<DomainRule>> RenamePatternAsync(
        string originalPattern,
        string newPattern,
        OpenTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var original = _serializer.NormalizePattern(originalPattern);
        var replacement = _serializer.NormalizePattern(newPattern);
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

        var oldKey = JsonContractSerializer.BuildPatternKey(original.Value.Host, original.Value.PathPrefix);
        var newRule = new DomainRule(replacement.Value.Host, target, replacement.Value.PathPrefix);
        if (oldKey == newRule.Pattern)
        {
            return await Task.Run(
                () => _lock.Run(() => UpsertCore(newRule)),
                cancellationToken).ConfigureAwait(false);
        }

        return await Task.Run(
            () => _lock.Run(() => RenameCore(oldKey, newRule)),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<int>> ExportRulesAsync(
        string filePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return OperationResult<int>.Failure(new UserError("EXPORT_PATH", "导出路径不能为空。"));
        }

        return await Task.Run(() =>
        {
            var destination = Path.GetFullPath(filePath);
            if (destination.Equals(_path, StringComparison.OrdinalIgnoreCase) ||
                destination.Equals(_configPath, StringComparison.OrdinalIgnoreCase) ||
                destination.Equals(_executablePath, StringComparison.OrdinalIgnoreCase))
            {
                return OperationResult<int>.Failure(new UserError(
                    "EXPORT_PATH", "备份不能覆盖正在使用的程序、配置或规则文件，请另选文件名。"));
            }

            var document = _serializer.ReadRules(_path);
            if (document.Result.FatalError is not null)
            {
                return OperationResult<int>.Failure(document.Result.FatalError);
            }

            var writeDoc = new RuleWriteDocument(document.Root, document.Entries);
            var validation = _serializer.ValidateRules(writeDoc);
            if (validation.FatalError is not null)
            {
                return OperationResult<int>.Failure(validation.FatalError);
            }

            var targetStore = new AtomicJsonFileStore(destination);
            var write = targetStore.Write(writeDoc, () => VerifyRules(destination, validation));
            return write.IsSuccess
                ? OperationResult<int>.Success(document.Result.Rules.Count)
                : OperationResult<int>.Failure(write.Error!);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<RuleImportSummary>> ImportRulesAsync(
        string filePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return OperationResult<RuleImportSummary>.Failure(new UserError("IMPORT_PATH", "导入路径不能为空。"));
        }

        return await Task.Run(() => _lock.Run(() =>
        {
            var source = _serializer.ReadRules(Path.GetFullPath(filePath));
            if (!source.Exists)
            {
                return OperationResult<RuleImportSummary>.Failure(new UserError("IMPORT_MISSING", "选择的规则文件不存在。"));
            }

            if (source.Result.FatalError is not null)
            {
                return OperationResult<RuleImportSummary>.Failure(source.Result.FatalError);
            }

            var latest = _serializer.ReadRules(_path);
            if (latest.Result.FatalError is not null)
            {
                return OperationResult<RuleImportSummary>.Failure(latest.Result.FatalError);
            }

            var skipped = source.Result.Issues.Select(issue => issue.Index).Distinct().Count();
            var incoming = source.Result.Rules;
            if (incoming.Count == 0)
            {
                return OperationResult<RuleImportSummary>.Success(new RuleImportSummary(0, 0, skipped));
            }

            var existingKeys = latest.Result.Rules.Select(r => r.Pattern).ToHashSet(StringComparer.Ordinal);
            var updated = incoming.Count(rule => existingKeys.Contains(rule.Pattern));
            var added = incoming.Count - updated;
            var finalWriteDoc = _serializer.MergeImport(latest, source);
            var finalValidation = _serializer.ValidateRules(finalWriteDoc);
            if (finalValidation.FatalError is not null)
            {
                return OperationResult<RuleImportSummary>.Failure(finalValidation.FatalError);
            }

            var write = _store.Write(finalWriteDoc, () => VerifyRules(_path, finalValidation));
            return write.IsSuccess
                ? OperationResult<RuleImportSummary>.Success(new RuleImportSummary(added, updated, skipped))
                : OperationResult<RuleImportSummary>.Failure(write.Error!);
        }), cancellationToken).ConfigureAwait(false);
    }

    private UserError? VerifyRules(string path, RuleReadResult expected)
    {
        var current = _serializer.ReadRules(path);
        if (current.Result.FatalError is not null)
        {
            return current.Result.FatalError;
        }

        return current.Exists && current.Result.Rules.SequenceEqual(expected.Rules) &&
               current.Result.Issues.Count == expected.Issues.Count
            ? null
            : new UserError("JSON_VERIFY", "写入后读取的规则与预期不一致。");
    }

    private OperationResult<DomainRule> RenameCore(
        string originalPattern,
        DomainRule newRule)
    {
        if (originalPattern == newRule.Pattern)
        {
            return UpsertCore(newRule);
        }

        var latest = _serializer.ReadRules(_path);
        if (latest.Result.FatalError is not null)
        {
            return OperationResult<DomainRule>.Failure(latest.Result.FatalError);
        }

        var merged = _serializer.MergeRenamePattern(latest, originalPattern, newRule);
        var validation = _serializer.ValidateRules(merged);
        if (validation.FatalError is not null)
        {
            return OperationResult<DomainRule>.Failure(validation.FatalError);
        }

        var write = _store.Write(merged, () => VerifyRename(originalPattern, newRule));
        return write.IsSuccess
            ? OperationResult<DomainRule>.Success(newRule)
            : OperationResult<DomainRule>.Failure(write.Error!);
    }

    private UserError? VerifyRename(string originalPattern, DomainRule expected)
    {
        var current = _serializer.ReadRules(_path);
        if (current.Result.FatalError is not null)
        {
            return current.Result.FatalError;
        }

        if (current.EntryHosts.Any(host => host == originalPattern))
        {
            return new UserError("JSON_VERIFY", "rules.json 仍包含改名前的旧规则。");
        }

        return VerifyUpsert(expected);
    }

    private OperationResult<DomainRule> UpsertCore(DomainRule rule)
    {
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

    private OperationResult<string> DeleteCore(string patternKey)
    {
        var latest = _serializer.ReadRules(_path);
        if (latest.Result.FatalError is not null)
        {
            return OperationResult<string>.Failure(latest.Result.FatalError);
        }

        var merged = _serializer.MergeDelete(latest, patternKey);
        var validation = _serializer.ValidateRules(merged);
        if (validation.FatalError is not null)
        {
            return OperationResult<string>.Failure(validation.FatalError);
        }

        var write = _store.Write(merged, () => VerifyDelete(patternKey));
        return write.IsSuccess
            ? OperationResult<string>.Success(patternKey)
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
            string.Equals(host, expected.Pattern, StringComparison.Ordinal));
        var matches = current.Result.Rules.Where(rule =>
            string.Equals(rule.Pattern, expected.Pattern, StringComparison.Ordinal)).ToArray();
        if (rawMatches != 1 || matches.Length != 1)
        {
            return new UserError("JSON_VERIFY", "rules.json 中本次规则不唯一。");
        }

        var actual = matches[0].Target;
        return actual.Kind == expected.Target.Kind &&
               string.Equals(actual.Id, expected.Target.Id, StringComparison.Ordinal)
            ? null
            : new UserError("JSON_VERIFY", "rules.json 未包含本次规则目标。");
    }

    private UserError? VerifyDelete(string patternKey)
    {
        var current = _serializer.ReadRules(_path);
        if (current.Result.FatalError is not null)
        {
            return current.Result.FatalError;
        }

        return current.EntryHosts.Any(host =>
            string.Equals(host, patternKey, StringComparison.Ordinal))
            ? new UserError("JSON_VERIFY", "rules.json 仍包含待删除规则。")
            : null;
    }
}

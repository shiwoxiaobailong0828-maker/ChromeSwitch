using System.IO;
using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;

namespace ChromeSwitch.Core.Persistence;

internal sealed record ConfigDocument(
    JsonObject Root,
    ConfigReadResult Result,
    bool Exists);

internal sealed record RuleDocument(
    JsonObject Root,
    RuleReadResult Result,
    IReadOnlyList<string?> EntryHosts,
    bool Exists)
{
    internal List<RuleEntry> Entries { get; } = [];
}

internal sealed record RuleEntry(JsonElement? Original, JsonObject? Replacement)
{
    internal void WriteTo(Utf8JsonWriter writer)
    {
        if (Original.HasValue)
        {
            Original.Value.WriteTo(writer);
            return;
        }

        if (Replacement is null)
        {
            throw new InvalidOperationException("规则项没有可写入内容。");
        }

        Replacement.WriteTo(writer);
    }
}

internal sealed record RuleWriteDocument(
    JsonObject Root,
    IReadOnlyList<RuleEntry> Entries)
{
    internal byte[] ToUtf8Bytes()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            foreach (var property in Root)
            {
                writer.WritePropertyName(property.Key);
                if (property.Key == "rules")
                {
                    writer.WriteStartArray();
                    foreach (var entry in Entries)
                    {
                        entry.WriteTo(writer);
                    }

                    writer.WriteEndArray();
                }
                else if (property.Value is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    property.Value.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return stream.ToArray();
    }
}

internal sealed class JsonContractSerializer
{
    internal const int MaxFileBytes = 4 * 1024 * 1024;
    private readonly IHostNameNormalizer _hostNameNormalizer;

    internal JsonContractSerializer(IHostNameNormalizer hostNameNormalizer)
    {
        _hostNameNormalizer = hostNameNormalizer ??
            throw new ArgumentNullException(nameof(hostNameNormalizer));
    }

    internal OperationResult<string> NormalizeHost(string? hostText)
    {
        return _hostNameNormalizer.NormalizeRuleHost(hostText);
    }

    internal OperationResult<(string Host, string? PathPrefix)> NormalizePattern(string? patternText)
    {
        if (_hostNameNormalizer is HostNameNormalizer extended)
        {
            return extended.NormalizeRulePattern(patternText);
        }

        var host = _hostNameNormalizer.NormalizeRuleHost(patternText);
        return host.IsSuccess
            ? OperationResult<(string Host, string? PathPrefix)>.Success((host.Value!, null))
            : OperationResult<(string Host, string? PathPrefix)>.Failure(host.Error!);
    }

    internal static string BuildPatternKey(string host, string? pathPrefix)
    {
        return string.IsNullOrEmpty(pathPrefix) ? host : $"{host}{pathPrefix}";
    }

    internal ConfigDocument ReadConfig(string path)
    {
        var file = ReadFile(path);
        if (file.Error is not null)
        {
            return new ConfigDocument(
                CreateDefaultConfig(),
                ConfigReadResult.Failure(file.Error),
                file.Exists);
        }

        if (!file.Exists)
        {
            return new ConfigDocument(
                CreateDefaultConfig(),
                ConfigReadResult.Success(AppConfig.Empty),
                false);
        }

        return ParseConfig(file.Bytes!, Path.GetFileName(path), file.Exists);
    }

    internal RuleDocument ReadRules(string path)
    {
        var file = ReadFile(path);
        if (file.Error is not null)
        {
            return new RuleDocument(
                CreateDefaultRules(),
                RuleReadResult.Failure(file.Error),
                [],
                file.Exists);
        }

        if (!file.Exists)
        {
            return new RuleDocument(
                CreateDefaultRules(),
                RuleReadResult.Success([]),
                [],
                false);
        }

        return ParseRules(file.Bytes!, Path.GetFileName(path), file.Exists);
    }

    internal ConfigReadResult ValidateConfig(JsonObject root)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(root);
            if (bytes.Length > MaxFileBytes)
            {
                return ConfigReadResult.Failure(new UserError(
                    "JSON_TOO_LARGE",
                    "config.json 超过 4 MiB 大小限制。"));
            }

            return ParseConfig(bytes, "config.json", true).Result;
        }
        catch (Exception exception) when (IsJsonOperationException(exception))
        {
            return ConfigReadResult.Failure(new UserError(
                "JSON_SCHEMA",
                "合并后的 config.json 未通过结构校验。"));
        }
    }

    internal RuleReadResult ValidateRules(RuleWriteDocument document)
    {
        try
        {
            var bytes = document.ToUtf8Bytes();
            if (bytes.Length > MaxFileBytes)
            {
                return RuleReadResult.Failure(new UserError(
                    "JSON_TOO_LARGE",
                    "rules.json 超过 4 MiB 大小限制。"));
            }

            return ParseRules(bytes, "rules.json", true).Result;
        }
        catch (Exception exception) when (IsJsonOperationException(exception))
        {
            return RuleReadResult.Failure(new UserError(
                "JSON_SCHEMA",
                "合并后的 rules.json 未通过结构校验。"));
        }
    }

    internal ChromeDisplayPreferences NormalizePreferences(
        ChromeDisplayPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return new ChromeDisplayPreferences(
            NormalizeIds(preferences.Order),
            NormalizeIds(preferences.Hidden));
    }

    internal OtherBrowserDisplayPreferences NormalizePreferences(
        OtherBrowserDisplayPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return new OtherBrowserDisplayPreferences(
            NormalizeIds(preferences.Order),
            NormalizeIds(preferences.Hidden));
    }

    internal JsonObject MergeChromePreferences(
        ConfigDocument document,
        ChromeDisplayPreferences preferences)
    {
        EnsureConfigShape(document.Root);
        ReplacePreferences(document.Root["chromeProfiles"]!.AsObject(), preferences);
        return document.Root;
    }

    internal JsonObject MergeOtherBrowserPreferences(
        ConfigDocument document,
        OtherBrowserDisplayPreferences preferences)
    {
        EnsureConfigShape(document.Root);
        ReplacePreferences(document.Root["otherBrowsers"]!.AsObject(), preferences);
        return document.Root;
    }

    internal RuleWriteDocument MergeUpsert(
        RuleDocument document,
        DomainRule rule)
    {
        EnsureRuleShape(document.Root);
        var entries = document.Entries;
        var matchingIndices = GetMatchingIndices(document.EntryHosts, rule.Pattern);
        var replacement = CreateUpsertReplacement(entries, matchingIndices, rule);
        foreach (var index in matchingIndices.OrderByDescending(index => index))
        {
            entries.RemoveAt(index);
        }

        var entry = new RuleEntry(null, replacement);
        if (matchingIndices.Count > 0)
        {
            entries.Insert(matchingIndices[0], entry);
        }
        else
        {
            entries.Add(entry);
        }

        return new RuleWriteDocument(document.Root, entries);
    }

    internal RuleWriteDocument MergeImport(RuleDocument current, RuleDocument source)
    {
        EnsureRuleShape(current.Root);
        var incoming = source.Result.Rules.ToDictionary(rule => rule.Pattern, StringComparer.Ordinal);
        var replaced = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<RuleEntry>(current.Entries.Count + incoming.Count);

        // Keep local order and metadata. Replace conflicts once, at the first matching slot.
        for (var i = 0; i < current.Entries.Count; i++)
        {
            var key = current.EntryHosts[i];
            if (key is null || !incoming.TryGetValue(key, out var rule))
            {
                entries.Add(current.Entries[i]);
            }
            else if (replaced.Add(key))
            {
                entries.Add(new RuleEntry(null, CreateUpsertReplacement(current.Entries, [i], rule)));
            }
        }

        // Copy valid new entries verbatim so fields from newer versions survive a round trip.
        for (var i = 0; i < source.Entries.Count; i++)
        {
            var key = source.EntryHosts[i];
            if (key is not null && incoming.ContainsKey(key) && !replaced.Contains(key))
            {
                entries.Add(source.Entries[i]);
            }
        }

        return new RuleWriteDocument(current.Root, entries);
    }

    private static JsonObject CreateUpsertReplacement(
        IReadOnlyList<RuleEntry> entries,
        IReadOnlyList<int> matchingIndices,
        DomainRule rule)
    {
        JsonObject replacement;
        if (matchingIndices.Count > 0 &&
            entries[matchingIndices[0]].Original is JsonElement original &&
            JsonNode.Parse(original.GetRawText()) is JsonObject originalObject)
        {
            replacement = originalObject;
            // Reading a JSON object with duplicate keys through JsonNode's indexer throws.
            // Explicitly replacing a malformed target may repair it without touching other rows.
            if (original.TryGetProperty("target", out var rawTarget) &&
                rawTarget.ValueKind == JsonValueKind.Object &&
                HasDuplicateKnown(rawTarget, "kind", "id"))
            {
                replacement["target"] = new JsonObject();
            }
        }
        else if (matchingIndices.Count > 0 &&
                 entries[matchingIndices[0]].Replacement is JsonObject existing)
        {
            replacement = (JsonObject)existing.DeepClone();
        }
        else
        {
            replacement = new JsonObject();
        }

        replacement["host"] = rule.Host;
        if (rule.PathPrefix is null)
        {
            replacement.Remove("pathPrefix");
        }
        else
        {
            replacement["pathPrefix"] = rule.PathPrefix;
        }

        if (replacement["target"] is not JsonObject target)
        {
            target = new JsonObject();
            replacement["target"] = target;
        }

        target["kind"] = rule.Target.Kind == OpenTargetKind.ChromeProfile
            ? "chromeProfile"
            : "otherBrowser";
        target["id"] = rule.Target.Id;
        return replacement;
    }

    internal JsonObject MergeTheme(ConfigDocument document, string? theme)
    {
        EnsureConfigShape(document.Root);
        var normalized = AppConfig.NormalizeTheme(theme);
        if (normalized is null)
        {
            document.Root.Remove("theme");
        }
        else
        {
            document.Root["theme"] = normalized;
        }

        return document.Root;
    }

    internal JsonObject MergeStripTracking(ConfigDocument document, bool enabled)
    {
        EnsureConfigShape(document.Root);
        document.Root["stripTrackingParameters"] = enabled;
        return document.Root;
    }

    internal static readonly JsonSerializerOptions DualJson = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    internal JsonObject MergeDual(ConfigDocument document, DualSettings dual)
    {
        EnsureConfigShape(document.Root);
        var block = document.Root["dual"] as JsonObject ?? new JsonObject();
        foreach (var pair in JsonSerializer.SerializeToNode(dual, DualJson)!.AsObject())
            block[pair.Key] = pair.Value?.DeepClone();
        if (block.Parent == null) document.Root["dual"] = block;
        return document.Root;
    }

    internal JsonObject MergeAutoSave(ConfigDocument document, bool enabled)
    {
        EnsureConfigShape(document.Root);
        document.Root["autoSavePreferences"] = enabled;
        return document.Root;
    }

    internal JsonObject MergeSourceAppRules(ConfigDocument document, IReadOnlyList<SourceAppRule> rules)
    {
        EnsureConfigShape(document.Root);
        var array = new JsonArray();
        foreach (var rule in rules)
        {
            array.Add(new JsonObject
            {
                ["processName"] = rule.ProcessName,
                ["action"] = rule.Action == SourceAppAction.Silent ? "silent" : "highlight",
                ["target"] = new JsonObject
                {
                    ["kind"] = rule.Target.Kind == OpenTargetKind.ChromeProfile
                        ? "chromeProfile"
                        : "otherBrowser",
                    ["id"] = rule.Target.Id,
                },
            });
        }

        document.Root["sourceAppRules"] = array;
        return document.Root;
    }

    internal RuleWriteDocument MergeRename(
        RuleDocument document,
        string originalHost,
        string newHost,
        OpenTarget target)
    {
        return MergeRenamePattern(document, originalHost, new DomainRule(newHost, target));
    }

    internal RuleWriteDocument MergeRenamePattern(
        RuleDocument document,
        string originalPattern,
        DomainRule newRule)
    {
        if (originalPattern == newRule.Pattern)
        {
            return MergeUpsert(document, newRule);
        }

        EnsureRuleShape(document.Root);
        var entries = document.Entries;
        var oldIndices = GetMatchingIndices(document.EntryHosts, originalPattern);
        var newIndices = GetMatchingIndices(document.EntryHosts, newRule.Pattern);
        var sourceIndices = newIndices.Count > 0 ? newIndices : oldIndices;
        var replacement = CreateUpsertReplacement(entries, sourceIndices, newRule);
        var insertionIndex = sourceIndices.Count > 0 ? sourceIndices[0] : entries.Count;
        var removed = oldIndices.Concat(newIndices).Distinct().OrderByDescending(index => index).ToArray();
        foreach (var index in removed)
        {
            entries.RemoveAt(index);
            if (index < insertionIndex)
            {
                insertionIndex--;
            }
        }

        entries.Insert(insertionIndex, new RuleEntry(null, replacement));
        return new RuleWriteDocument(document.Root, entries);
    }

    internal RuleWriteDocument MergeDelete(RuleDocument document, string normalizedHost)
    {
        EnsureRuleShape(document.Root);
        var entries = document.Entries;
        var matchingIndices = GetMatchingIndices(document.EntryHosts, normalizedHost);
        foreach (var index in matchingIndices.OrderByDescending(index => index))
        {
            entries.RemoveAt(index);
        }

        return new RuleWriteDocument(document.Root, entries);
    }

    private ConfigDocument ParseConfig(
        byte[] bytes,
        string fileName,
        bool exists)
    {
        try
        {
            using var json = JsonDocument.Parse(bytes, StrictJsonOptions);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return ConfigFailure(fileName, "JSON_ROOT", "根节点必须是对象。", exists);
            }

            if (HasDuplicateKnown(
                    root,
                    "schemaVersion",
                    "chromeProfiles",
                    "otherBrowsers",
                    "theme",
                    "stripTrackingParameters",
                    "autoSavePreferences",
                    "dual",
                    "sourceAppRules"))
            {
                return ConfigFailure(
                    fileName,
                    "JSON_DUPLICATE",
                    "根对象包含重复的已知属性。",
                    exists);
            }

            var versionError = ValidateVersion(root, fileName);
            if (versionError is not null)
            {
                return ConfigFailure(versionError, exists);
            }

            var chrome = ReadPreferences(
                root,
                "chromeProfiles",
                "Chrome 账号",
                fileName);
            if (chrome.Error is not null)
            {
                return ConfigFailure(chrome.Error, exists);
            }

            var other = ReadPreferences(
                root,
                "otherBrowsers",
                "其他浏览器",
                fileName);
            if (other.Error is not null)
            {
                return ConfigFailure(other.Error, exists);
            }

            var extraWarnings = new List<UserError>();
            string? theme = null;
            if (root.TryGetProperty("theme", out var themeElement))
            {
                if (themeElement.ValueKind == JsonValueKind.String)
                {
                    theme = AppConfig.NormalizeTheme(themeElement.GetString());
                    if (theme is null)
                    {
                        extraWarnings.Add(JsonError(fileName, "CONFIG_THEME", "theme 取值无效，已忽略。"));
                    }
                }
                else if (themeElement.ValueKind != JsonValueKind.Null)
                {
                    extraWarnings.Add(JsonError(fileName, "CONFIG_THEME", "theme 必须是字符串，已忽略。"));
                }
            }

            var stripTracking = ReadOptionalBool(root, "stripTrackingParameters", fileName, extraWarnings);
            var autoSave = ReadOptionalBool(root, "autoSavePreferences", fileName, extraWarnings);
            var sourceAppRules = ReadSourceAppRules(root, fileName, extraWarnings);

            if (JsonNode.Parse(bytes) is not JsonObject nodeRoot)
            {
                return ConfigFailure(fileName, "JSON_ROOT", "根节点必须是对象。", exists);
            }

            var dual = new DualSettings();
            if (root.TryGetProperty("dual", out var dualElement))
            {
                dual = dualElement.Deserialize<DualSettings>(DualJson) ?? throw new JsonException();
                if (dual.Validate() is { } error)
                    return ConfigFailure(fileName, "CONFIG_DUAL", error, exists);
            }
            var config = new AppConfig(
                new ChromeDisplayPreferences(chrome.Order, chrome.Hidden),
                new OtherBrowserDisplayPreferences(other.Order, other.Hidden),
                theme,
                stripTracking,
                autoSave,
                sourceAppRules) { Dual = dual };
            var warnings = chrome.Warnings.Concat(other.Warnings).Concat(extraWarnings).ToArray();
            return new ConfigDocument(
                nodeRoot,
                ConfigReadResult.Success(config, warnings),
                exists);
        }
        catch (Exception exception) when (IsJsonOperationException(exception))
        {
            return ConfigFailure(
                fileName,
                "JSON_INVALID",
                "内容为空、JSON 语法损坏或结构无法读取。",
                exists);
        }
    }

    internal RuleDocument ParseRules(
        byte[] bytes,
        string fileName,
        bool exists)
    {
        try
        {
            using var json = JsonDocument.Parse(bytes, StrictJsonOptions);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return RuleFailure(fileName, "JSON_ROOT", "根节点必须是对象。", exists);
            }

            if (HasDuplicateKnown(root, "schemaVersion", "rules"))
            {
                return RuleFailure(
                    fileName,
                    "JSON_DUPLICATE",
                    "根对象包含重复的已知属性。",
                    exists);
            }

            var versionError = ValidateVersion(root, fileName);
            if (versionError is not null)
            {
                return RuleFailure(versionError, exists);
            }

            if (root.TryGetProperty("rules", out var rulesElement) &&
                rulesElement.ValueKind != JsonValueKind.Array)
            {
                return RuleFailure(
                    fileName,
                    "JSON_TYPE",
                    "rules 字段必须是对象数组。",
                    exists);
            }

            if (JsonNode.Parse(bytes) is not JsonObject nodeRoot)
            {
                return RuleFailure(fileName, "JSON_ROOT", "根节点必须是对象。", exists);
            }

            if (!root.TryGetProperty("rules", out rulesElement))
            {
                return new RuleDocument(
                    nodeRoot,
                    RuleReadResult.Success([]),
                    [],
                    exists);
            }

            var rawEntries = rulesElement.EnumerateArray()
                .Select(item => new RuleEntry(item.Clone(), null))
                .ToArray();
            var candidates = new List<RuleCandidate>();
            var issues = new List<RuleIssue>();
            var entryHosts = new List<string?>();
            var index = 0;
            foreach (var item in rulesElement.EnumerateArray())
            {
                ReadRuleItem(
                    item,
                    index,
                    fileName,
                    candidates,
                    issues,
                    entryHosts);
                index++;
            }

            var indicesByHost = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (var entryIndex = 0; entryIndex < entryHosts.Count; entryIndex++)
            {
                var host = entryHosts[entryIndex];
                if (host is null)
                {
                    continue;
                }

                if (!indicesByHost.TryGetValue(host, out var indices))
                {
                    indices = [];
                    indicesByHost.Add(host, indices);
                }

                indices.Add(entryIndex);
            }

            var conflictingHosts = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in indicesByHost.Where(pair => pair.Value.Count > 1))
            {
                conflictingHosts.Add(pair.Key);
                foreach (var conflictIndex in pair.Value)
                {
                    issues.Add(new RuleIssue(
                        conflictIndex,
                        "RULE_CONFLICT",
                        $"{fileName} 第 {conflictIndex + 1} 项与同一主机的其他规则冲突，冲突项均不参与自动匹配。"));
                }
            }

            var validRules = candidates
                .Where(candidate => !conflictingHosts.Contains(candidate.Rule.Pattern))
                .Select(candidate => candidate.Rule)
                .ToList();

            var result = new RuleDocument(
                nodeRoot,
                RuleReadResult.Success(validRules, issues),
                entryHosts,
                exists);
            result.Entries.AddRange(rawEntries);
            return result;
        }
        catch (Exception exception) when (IsJsonOperationException(exception))
        {
            return RuleFailure(
                fileName,
                "JSON_INVALID",
                "内容为空、JSON 语法损坏或结构无法读取。",
                exists);
        }
    }

    private void ReadRuleItem(
        JsonElement item,
        int index,
        string fileName,
        List<RuleCandidate> candidates,
        List<RuleIssue> issues,
        List<string?> entryHosts)
    {
        entryHosts.Add(null);
        if (item.ValueKind != JsonValueKind.Object ||
            HasDuplicateKnown(item, "host", "pathPrefix", "target"))
        {
            issues.Add(InvalidRule(fileName, index, "规则项结构或已知属性重复。"));
            return;
        }

        if (!item.TryGetProperty("host", out var hostElement) ||
            hostElement.ValueKind != JsonValueKind.String)
        {
            issues.Add(InvalidRule(fileName, index, "规则项缺少字符串 host。"));
            return;
        }

        var rawHost = hostElement.GetString();
        OperationResult<string> host;
        if (rawHost is not null && rawHost.StartsWith("*.", StringComparison.Ordinal))
        {
            var pattern = NormalizePattern(rawHost);
            host = pattern.IsSuccess && pattern.Value.PathPrefix is null
                ? OperationResult<string>.Success(pattern.Value.Host)
                : OperationResult<string>.Failure(pattern.Error ?? new UserError("URL_HOST", "规则项主机名无效。"));
        }
        else
        {
            host = _hostNameNormalizer.NormalizeRuleHost(rawHost);
        }

        if (!host.IsSuccess)
        {
            issues.Add(InvalidRule(fileName, index, "规则项主机名无效。"));
            return;
        }

        string? normalizedPath = null;
        if (item.TryGetProperty("pathPrefix", out var pathElement) &&
            pathElement.ValueKind != JsonValueKind.Null)
        {
            if (pathElement.ValueKind != JsonValueKind.String)
            {
                issues.Add(InvalidRule(fileName, index, "pathPrefix 必须是字符串。"));
                return;
            }

            var pathResult = HostNameNormalizer.NormalizePathPrefix(pathElement.GetString());
            if (!pathResult.IsSuccess)
            {
                issues.Add(InvalidRule(fileName, index, "pathPrefix 格式无效。"));
                return;
            }

            normalizedPath = pathResult.Value;
        }

        var normalizedHost = host.Value!;
        var patternKey = BuildPatternKey(normalizedHost, normalizedPath);
        entryHosts[index] = patternKey;
        if (!item.TryGetProperty("target", out var targetElement) ||
            targetElement.ValueKind != JsonValueKind.Object ||
            HasDuplicateKnown(targetElement, "kind", "id"))
        {
            issues.Add(InvalidRule(fileName, index, "规则项必须包含唯一 target 对象。"));
            return;
        }

        if (!targetElement.TryGetProperty("kind", out var kindElement) ||
            kindElement.ValueKind != JsonValueKind.String ||
            !targetElement.TryGetProperty("id", out var idElement) ||
            idElement.ValueKind != JsonValueKind.String)
        {
            issues.Add(InvalidRule(fileName, index, "target.kind 和 target.id 必须是必填字符串。"));
            return;
        }

        var kindText = kindElement.GetString();
        var kind = kindText switch
        {
            "chromeProfile" => OpenTargetKind.ChromeProfile,
            "otherBrowser" => OpenTargetKind.OtherBrowser,
            _ => (OpenTargetKind?)null,
        };
        var id = idElement.GetString();
        if (kind is null || !TargetIdValidator.IsValid(id))
        {
            issues.Add(InvalidRule(fileName, index, "规则目标类型或逻辑 ID 无效。"));
            return;
        }

        candidates.Add(new RuleCandidate(
            index,
            new DomainRule(
                normalizedHost,
                new OpenTarget(kind.Value, id!),
                normalizedPath)));
    }

    private static bool ReadOptionalBool(
        JsonElement root,
        string propertyName,
        string fileName,
        List<UserError> warnings)
    {
        if (!root.TryGetProperty(propertyName, out var element))
        {
            return false;
        }

        if (element.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.False || element.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        warnings.Add(JsonError(fileName, "CONFIG_TYPE", $"{propertyName} 必须是布尔值，已按默认值处理。"));
        return false;
    }

    private static List<SourceAppRule> ReadSourceAppRules(
        JsonElement root,
        string fileName,
        List<UserError> warnings)
    {
        var result = new List<SourceAppRule>();
        if (!root.TryGetProperty("sourceAppRules", out var array))
        {
            return result;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            warnings.Add(JsonError(fileName, "CONFIG_SOURCE_APPS", "sourceAppRules 必须是数组，已忽略。"));
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("processName", out var procEl) ||
                procEl.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("target", out var targetEl) ||
                targetEl.ValueKind != JsonValueKind.Object ||
                !targetEl.TryGetProperty("kind", out var kindEl) ||
                kindEl.ValueKind != JsonValueKind.String ||
                !targetEl.TryGetProperty("id", out var idEl) ||
                idEl.ValueKind != JsonValueKind.String)
            {
                warnings.Add(JsonError(fileName, "CONFIG_SOURCE_APPS", "sourceAppRules 中存在无效条目，已跳过。"));
                continue;
            }

            var processName = SourceAppRule.NormalizeProcessName(procEl.GetString());
            var kind = kindEl.GetString() switch
            {
                "chromeProfile" => OpenTargetKind.ChromeProfile,
                "otherBrowser" => OpenTargetKind.OtherBrowser,
                _ => (OpenTargetKind?)null,
            };
            var id = idEl.GetString();
            if (string.IsNullOrWhiteSpace(processName) ||
                kind is null ||
                !TargetIdValidator.IsValid(id) ||
                !seen.Add(processName))
            {
                warnings.Add(JsonError(fileName, "CONFIG_SOURCE_APPS", "sourceAppRules 中存在重复或非法条目，已跳过。"));
                continue;
            }

            var action = SourceAppAction.Highlight;
            if (item.TryGetProperty("action", out var actionEl) && actionEl.ValueKind == JsonValueKind.String)
            {
                action = string.Equals(actionEl.GetString(), "silent", StringComparison.OrdinalIgnoreCase)
                    ? SourceAppAction.Silent
                    : SourceAppAction.Highlight;
            }

            result.Add(new SourceAppRule(processName, new OpenTarget(kind.Value, id!), action));
        }

        return result;
    }

    private static PreferenceReadResult ReadPreferences(
        JsonElement root,
        string sectionName,
        string displayName,
        string fileName)
    {
        var result = new PreferenceReadResult();
        if (!root.TryGetProperty(sectionName, out var section))
        {
            return result;
        }

        if (section.ValueKind != JsonValueKind.Object)
        {
            result.Error = JsonError(fileName, "JSON_TYPE", $"{sectionName} 必须是对象。");
            return result;
        }

        if (HasDuplicateKnown(section, "order", "hidden"))
        {
            result.Error = JsonError(
                fileName,
                "JSON_DUPLICATE",
                $"{sectionName} 包含重复的已知属性。");
            return result;
        }

        result.Error = ReadIdArray(
            section,
            "order",
            displayName,
            fileName,
            result.Order,
            result.Warnings);
        if (result.Error is not null)
        {
            return result;
        }

        result.Error = ReadIdArray(
            section,
            "hidden",
            displayName,
            fileName,
            result.Hidden,
            result.Warnings);
        return result;
    }

    private static UserError? ReadIdArray(
        JsonElement section,
        string propertyName,
        string displayName,
        string fileName,
        List<string> destination,
        List<UserError> warnings)
    {
        if (!section.TryGetProperty(propertyName, out var array))
        {
            return null;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            return JsonError(fileName, "JSON_TYPE", $"{propertyName} 必须是字符串数组。");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String)
            {
                return JsonError(
                    fileName,
                    "JSON_TYPE",
                    $"{propertyName} 中只能包含字符串 ID。");
            }

            var id = element.GetString();
            if (!TargetIdValidator.IsValid(id))
            {
                warnings.Add(JsonError(
                    fileName,
                    "CONFIG_INVALID_ID",
                    $"{fileName} 中一个{displayName} ID 无效，已忽略该项。"));
                continue;
            }

            if (!seen.Add(id!))
            {
                warnings.Add(JsonError(
                    fileName,
                    "CONFIG_DUPLICATE_ID",
                    $"{fileName} 中{displayName}{propertyName} 存在重复 ID，已去重。"));
                continue;
            }

            destination.Add(id!);
        }

        return null;
    }

    private static IReadOnlyList<string> NormalizeIds(IEnumerable<string> ids)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (!TargetIdValidator.IsValid(id))
            {
                throw new InvalidDataException("显示偏好包含无效的逻辑 ID。");
            }

            if (seen.Add(id))
            {
                result.Add(id);
            }
        }

        return result;
    }

    private static void ReplacePreferences<T>(
        JsonObject section,
        T preferences)
    {
        IReadOnlyList<string> order;
        IReadOnlyList<string> hidden;
        switch (preferences)
        {
            case ChromeDisplayPreferences chrome:
                order = chrome.Order;
                hidden = chrome.Hidden;
                break;
            case OtherBrowserDisplayPreferences other:
                order = other.Order;
                hidden = other.Hidden;
                break;
            default:
                throw new ArgumentException("未知显示偏好类型。", nameof(preferences));
        }

        section["order"] = ToArray(order);
        section["hidden"] = ToArray(hidden);
    }

    private static List<int> GetMatchingIndices(
        IReadOnlyList<string?> entryHosts,
        string normalizedHost)
    {
        var indices = new List<int>();
        for (var index = 0; index < entryHosts.Count; index++)
        {
            if (string.Equals(entryHosts[index], normalizedHost, StringComparison.Ordinal))
            {
                indices.Add(index);
            }
        }

        return indices;
    }

    private static JsonArray ToArray(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values)
        {
            array.Add(value);
        }

        return array;
    }

    private static JsonObject CreateDefaultConfig()
    {
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["chromeProfiles"] = EmptyPreferences(),
            ["otherBrowsers"] = EmptyPreferences(),
        };
    }

    private static JsonObject EmptyPreferences()
    {
        return new JsonObject
        {
            ["order"] = new JsonArray(),
            ["hidden"] = new JsonArray(),
        };
    }

    private static JsonObject CreateDefaultRules()
    {
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["rules"] = new JsonArray(),
        };
    }

    private static void EnsureConfigShape(JsonObject root)
    {
        root["schemaVersion"] = 1;
        EnsurePreferences(root, "chromeProfiles");
        EnsurePreferences(root, "otherBrowsers");
    }

    private static void EnsurePreferences(JsonObject root, string name)
    {
        if (root[name] is not JsonObject section)
        {
            section = new JsonObject();
            root[name] = section;
        }

        section["order"] ??= new JsonArray();
        section["hidden"] ??= new JsonArray();
    }

    private static void EnsureRuleShape(JsonObject root)
    {
        root["schemaVersion"] = 1;
        root["rules"] ??= new JsonArray();
    }

    private static bool HasDuplicateKnown(
        JsonElement element,
        params string[] knownNames)
    {
        var known = new HashSet<string>(knownNames, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (known.Contains(property.Name) && !seen.Add(property.Name))
            {
                return true;
            }
        }

        return false;
    }

    private static UserError? ValidateVersion(JsonElement root, string fileName)
    {
        if (!root.TryGetProperty("schemaVersion", out var version))
        {
            return null;
        }

        if (version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var number) ||
            number < 1)
        {
            return JsonError(
                fileName,
                "JSON_VERSION",
                "schemaVersion 必须是大于等于 1 的整数。");
        }

        return number > 1
            ? JsonError(
                fileName,
                "JSON_VERSION_FUTURE",
                "文件版本较新，当前版本无法安全读取或写入。")
            : null;
    }

    private static FileReadResult ReadFile(string path)
    {
        var fileName = Path.GetFileName(path);
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0)
            {
                return new FileReadResult(
                    null,
                    true,
                    JsonError(fileName, "JSON_EMPTY", "文件为空，无法安全读取。"));
            }

            if (stream.Length > MaxFileBytes)
            {
                return new FileReadResult(
                    null,
                    true,
                    JsonError(fileName, "JSON_TOO_LARGE", "文件超过 4 MiB 大小限制。"));
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1)
            {
                return new FileReadResult(
                    null,
                    true,
                    JsonError(fileName, "JSON_IO", "文件在读取期间发生变化，请重试。"));
            }

            return new FileReadResult(bytes, true, null);
        }
        catch (Exception exception) when (
            exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new FileReadResult(null, false, null);
        }
        catch (Exception exception) when (IsFileReadException(exception))
        {
            return new FileReadResult(
                null,
                true,
                JsonError(fileName, "JSON_IO", "文件无法读取，请检查路径和访问权限。"));
        }
    }

    private static ConfigDocument ConfigFailure(
        string fileName,
        string code,
        string reason,
        bool exists)
    {
        return ConfigFailure(JsonError(fileName, code, reason), exists);
    }

    private static ConfigDocument ConfigFailure(UserError error, bool exists)
    {
        return new ConfigDocument(
            CreateDefaultConfig(),
            ConfigReadResult.Failure(error),
            exists);
    }

    private static RuleDocument RuleFailure(
        string fileName,
        string code,
        string reason,
        bool exists)
    {
        return RuleFailure(JsonError(fileName, code, reason), exists);
    }

    private static RuleDocument RuleFailure(UserError error, bool exists)
    {
        return new RuleDocument(
            CreateDefaultRules(),
            RuleReadResult.Failure(error),
            [],
            exists);
    }

    private static RuleIssue InvalidRule(
        string fileName,
        int index,
        string reason)
    {
        return new RuleIssue(
            index,
            "RULE_INVALID",
            $"{fileName} 第 {index + 1} 项无效：{reason}已跳过该项。");
    }

    private static UserError JsonError(
        string fileName,
        string code,
        string reason)
    {
        return new UserError(code, $"{fileName}：{reason}");
    }

    private static bool IsFileReadException(Exception exception)
    {
        return exception is IOException or
            UnauthorizedAccessException or
            SecurityException or
            NotSupportedException or
            ArgumentException or
            OverflowException;
    }

    private static bool IsJsonOperationException(Exception exception)
    {
        return exception is JsonException or
            InvalidOperationException or
            ArgumentException or
            InvalidDataException;
    }

    private static JsonDocumentOptions StrictJsonOptions => new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 64,
    };

    private sealed record FileReadResult(
        byte[]? Bytes,
        bool Exists,
        UserError? Error);

    private sealed class PreferenceReadResult
    {
        public List<string> Order { get; } = [];

        public List<string> Hidden { get; } = [];

        public List<UserError> Warnings { get; } = [];

        public UserError? Error { get; set; }
    }

    private sealed record RuleCandidate(int Index, DomainRule Rule);
}

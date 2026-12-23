using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

internal interface IAppSettingsRepository
{
    Task<OperationResult<AppConfig>> SaveThemeAsync(
        string? theme,
        CancellationToken cancellationToken);

    Task<OperationResult<AppConfig>> SaveStripTrackingAsync(
        bool enabled,
        CancellationToken cancellationToken);

    Task<OperationResult<AppConfig>> SaveAutoSaveAsync(
        bool enabled,
        CancellationToken cancellationToken);

    Task<OperationResult<AppConfig>> SaveSourceAppRulesAsync(
        IReadOnlyList<SourceAppRule> rules,
        CancellationToken cancellationToken);
}

internal interface IRulePatternRepository
{
    Task<OperationResult<DomainRule>> UpsertPatternAsync(
        string patternText,
        OpenTarget target,
        CancellationToken cancellationToken);

    Task<OperationResult<DomainRule>> RenamePatternAsync(
        string originalPattern,
        string newPattern,
        OpenTarget target,
        CancellationToken cancellationToken);

    Task<OperationResult<string>> DeletePatternAsync(
        string patternText,
        CancellationToken cancellationToken);
}

internal interface IRuleImportExportRepository
{
    Task<OperationResult<int>> ExportRulesAsync(
        string filePath,
        CancellationToken cancellationToken);

    Task<OperationResult<RuleImportSummary>> ImportRulesAsync(
        string filePath,
        CancellationToken cancellationToken);
}

public sealed record RuleImportSummary(
    int Added,
    int Updated,
    int Skipped);

internal interface IPortableDirectoryProbe
{
    bool IsWritable();
}

internal interface IParentProcessInspector
{
    string? TryGetParentProcessName();
}

namespace ChromeSwitch.Core.Models;

public sealed record UserError(string Code, string UserMessage);

public sealed record OperationResult<T>
{
    private OperationResult(bool isSuccess, T? value, UserError? error)
    {
        IsSuccess = isSuccess;
        Value = value;
        Error = error;
    }

    public bool IsSuccess { get; }

    public T? Value { get; }

    public UserError? Error { get; }

    public static OperationResult<T> Success(T? value)
    {
        return new OperationResult<T>(true, value, null);
    }

    public static OperationResult<T> Failure(UserError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new OperationResult<T>(false, default, error);
    }
}

public sealed record CatalogReadResult<T>
{
    private CatalogReadResult(
        IEnumerable<T> items,
        IEnumerable<UserError> warnings,
        UserError? fatalError)
    {
        Items = ModelCollections.Freeze(items);
        Warnings = ModelCollections.Freeze(warnings);
        FatalError = fatalError;
    }

    public IReadOnlyList<T> Items { get; }

    public IReadOnlyList<UserError> Warnings { get; }

    public UserError? FatalError { get; }

    public bool IsSuccess => FatalError is null;

    public static CatalogReadResult<T> Success(
        IEnumerable<T> items,
        IEnumerable<UserError>? warnings = null)
    {
        return new CatalogReadResult<T>(items, warnings ?? [], null);
    }

    public static CatalogReadResult<T> Failure(
        UserError error,
        IEnumerable<UserError>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new CatalogReadResult<T>([], warnings ?? [], error);
    }
}

public sealed record ConfigReadResult
{
    private ConfigReadResult(
        AppConfig config,
        IEnumerable<UserError> warnings,
        UserError? fatalError)
    {
        Config = config;
        Warnings = ModelCollections.Freeze(warnings);
        FatalError = fatalError;
    }

    public AppConfig Config { get; }

    public IReadOnlyList<UserError> Warnings { get; }

    public UserError? FatalError { get; }

    public bool IsSuccess => FatalError is null;

    public static ConfigReadResult Success(
        AppConfig config,
        IEnumerable<UserError>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new ConfigReadResult(config, warnings ?? [], null);
    }

    public static ConfigReadResult Failure(UserError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new ConfigReadResult(AppConfig.Empty, [], error);
    }
}

public sealed record RuleReadResult
{
    private RuleReadResult(
        IEnumerable<DomainRule> rules,
        IEnumerable<RuleIssue> issues,
        UserError? fatalError)
    {
        Rules = ModelCollections.Freeze(rules);
        Issues = ModelCollections.Freeze(issues);
        FatalError = fatalError;
    }

    public IReadOnlyList<DomainRule> Rules { get; }

    public IReadOnlyList<RuleIssue> Issues { get; }

    public UserError? FatalError { get; }

    public bool IsSuccess => FatalError is null;

    public static RuleReadResult Success(
        IEnumerable<DomainRule> rules,
        IEnumerable<RuleIssue>? issues = null)
    {
        return new RuleReadResult(rules, issues ?? [], null);
    }

    public static RuleReadResult Failure(UserError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new RuleReadResult([], [], error);
    }
}

public sealed record ProcessLaunchResult(int ProcessId);

public sealed record LinkCompletion(
    PickerOrigin Origin,
    bool RuleSaved,
    ProcessLaunchResult LaunchResult);

public enum RegistrationState
{
    NotRegistered,
    RegisteredCurrent,
    RegisteredDifferentPath,
    IncompleteOrConflict,
    ReadFailed,
}

public sealed record RegistrationStatus(
    RegistrationState State,
    string? UserMessage);

public sealed record RegistrationSummary(
    bool Changed,
    string UserMessage);

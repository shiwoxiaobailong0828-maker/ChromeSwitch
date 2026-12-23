namespace ChromeSwitch.Core.Models;

public sealed record DomainRule
{
    public DomainRule(string host, OpenTarget target)
        : this(host, target, null)
    {
    }

    public DomainRule(string host, OpenTarget target, string? pathPrefix)
    {
        Host = host;
        Target = target;
        PathPrefix = string.IsNullOrEmpty(pathPrefix) ? null : pathPrefix;
    }

    public string Host { get; }

    public OpenTarget Target { get; }

    public string? PathPrefix { get; }

    public string Pattern => PathPrefix is null ? Host : $"{Host}{PathPrefix}";

    public bool IsWildcard => Host.StartsWith("*.", StringComparison.Ordinal);
}

public sealed record RuleIssue(
    int Index,
    string Code,
    string UserMessage);

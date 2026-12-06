namespace ChromeSwitch.Core.Models;

public sealed record DomainRule(string Host, OpenTarget Target);

public sealed record RuleIssue(
    int Index,
    string Code,
    string UserMessage);

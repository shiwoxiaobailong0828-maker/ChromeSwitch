using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public sealed class RuleMatcher : IRuleMatcher
{
    public OperationResult<DomainRule?> Match(
        string normalizedHost,
        IReadOnlyList<DomainRule> rules)
    {
        ArgumentException.ThrowIfNullOrEmpty(normalizedHost);
        ArgumentNullException.ThrowIfNull(rules);
        var matches = new List<DomainRule>();
        foreach (var rule in rules)
        {
            if (rule is null || rule.Target is null || string.IsNullOrEmpty(rule.Host))
            {
                return OperationResult<DomainRule?>.Failure(new UserError(
                    "RULE_INVALID",
                    "规则集合包含无效项，无法安全匹配。"));
            }

            if (string.Equals(rule.Host, normalizedHost, StringComparison.Ordinal))
            {
                matches.Add(rule);
            }
        }

        if (matches.Count > 1)
        {
            return OperationResult<DomainRule?>.Failure(new UserError(
                "RULE_CONFLICT",
                "当前主机存在冲突规则，未选择任何自动目标。"));
        }

        return OperationResult<DomainRule?>.Success(
            matches.Count == 1 ? matches[0] : null);
    }
}

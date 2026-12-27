using System.Text;
using System.Text.RegularExpressions;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Services;

public sealed class RuleMatcher : IRuleMatcher
{
    public OperationResult<DomainRule?> Match(
        string normalizedHost,
        IReadOnlyList<DomainRule> rules)
    {
        return Match(normalizedHost, "/", rules);
    }

    public OperationResult<DomainRule?> Match(
        ValidatedUrl url,
        IReadOnlyList<DomainRule> rules)
    {
        ArgumentNullException.ThrowIfNull(url);
        return Match(url.NormalizedHost, url.ParsedUri.AbsolutePath, rules);
    }

    public OperationResult<DomainRule?> Match(
        string normalizedHost,
        string urlPath,
        IReadOnlyList<DomainRule> rules)
    {
        ArgumentException.ThrowIfNullOrEmpty(normalizedHost);
        ArgumentNullException.ThrowIfNull(rules);
        var normalizedPath = string.IsNullOrEmpty(urlPath) ? "/" : EscapeUnicodePath(urlPath);

        var candidates = new List<(int Tier, int HostLength, int PathLength, DomainRule Rule)>();
        foreach (var rule in rules)
        {
            if (rule is null || rule.Target is null || string.IsNullOrEmpty(rule.Host))
            {
                return OperationResult<DomainRule?>.Failure(new UserError(
                    "RULE_INVALID",
                    "规则集合包含无效项，无法安全匹配。"));
            }

            if (!MatchesHost(rule.Host, normalizedHost, out var isWildcard, out var matchedHostLength))
            {
                continue;
            }

            var pathLength = 0;
            if (rule.PathPrefix is not null)
            {
                var prefix = EscapeUnicodePath(rule.PathPrefix);
                if (!MatchesPathPrefix(prefix, normalizedPath))
                {
                    continue;
                }

                pathLength = prefix.Length;
            }

            // Tier priority (higher wins):
            // 4 = exact host + path prefix
            // 3 = exact host only
            // 2 = wildcard host + path prefix
            // 1 = wildcard host only
            var tier = (isWildcard, pathLength > 0) switch
            {
                (false, true) => 4,
                (false, false) => 3,
                (true, true) => 2,
                (true, false) => 1,
            };
            candidates.Add((tier, matchedHostLength, pathLength, rule));
        }

        if (candidates.Count == 0)
        {
            return OperationResult<DomainRule?>.Success(null);
        }

        var bestTier = candidates.Max(item => item.Tier);
        var bestHostLength = candidates.Where(item => item.Tier == bestTier).Max(item => item.HostLength);
        var bestPathLength = candidates
            .Where(item => item.Tier == bestTier && item.HostLength == bestHostLength)
            .Max(item => item.PathLength);
        var winners = candidates
            .Where(item =>
                item.Tier == bestTier &&
                item.HostLength == bestHostLength &&
                item.PathLength == bestPathLength)
            .Select(item => item.Rule)
            .ToArray();

        if (winners.Length > 1)
        {
            return OperationResult<DomainRule?>.Failure(new UserError(
                "RULE_CONFLICT",
                "当前网址存在冲突规则，未选择任何自动目标。"));
        }

        return OperationResult<DomainRule?>.Success(winners[0]);
    }

    private static bool MatchesHost(
        string ruleHost,
        string normalizedHost,
        out bool isWildcard,
        out int specificityLength)
    {
        if (ruleHost.StartsWith("*.", StringComparison.Ordinal))
        {
            isWildcard = true;
            var suffix = ruleHost[1..]; // includes leading dot: ".company.com"
            specificityLength = suffix.Length;
            return normalizedHost.Length > suffix.Length &&
                   normalizedHost.EndsWith(suffix, StringComparison.Ordinal);
        }

        isWildcard = false;
        specificityLength = ruleHost.Length;
        return string.Equals(ruleHost, normalizedHost, StringComparison.Ordinal);
    }

    // AbsolutePath is escaped. Encode only literal Unicode, never double-encode
    // existing escapes or turn an encoded slash into a segment separator.
    private static string EscapeUnicodePath(string path) =>
        Ascii.IsValid(path)
            ? path
            : Regex.Replace(path, @"[^\x00-\x7F]+", match => Uri.EscapeDataString(match.Value));

    private static bool MatchesPathPrefix(string pathPrefix, string urlPath)
    {
        if (!urlPath.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return urlPath.Length == pathPrefix.Length ||
               urlPath[pathPrefix.Length] == '/';
    }
}

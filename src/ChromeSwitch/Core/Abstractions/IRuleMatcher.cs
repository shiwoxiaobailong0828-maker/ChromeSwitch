using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IRuleMatcher
{
    OperationResult<DomainRule?> Match(
        string normalizedHost,
        IReadOnlyList<DomainRule> rules);
}

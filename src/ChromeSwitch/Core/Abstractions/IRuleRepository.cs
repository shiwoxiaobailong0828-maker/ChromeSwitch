using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IRuleRepository
{
    Task<RuleReadResult> LoadAsync(CancellationToken cancellationToken);

    Task<OperationResult<DomainRule>> UpsertAsync(
        string hostText,
        OpenTarget target,
        CancellationToken cancellationToken);

    Task<OperationResult<string>> DeleteAsync(
        string hostText,
        CancellationToken cancellationToken);
}

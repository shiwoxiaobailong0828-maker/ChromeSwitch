using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

internal interface IRuleRenameRepository
{
    Task<OperationResult<DomainRule>> RenameAsync(
        string originalHost,
        string newHost,
        OpenTarget target,
        CancellationToken cancellationToken);
}

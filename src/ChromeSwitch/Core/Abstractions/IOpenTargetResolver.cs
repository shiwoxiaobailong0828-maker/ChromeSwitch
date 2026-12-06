using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IOpenTargetResolver
{
    Task<OperationResult<ResolvedLaunchTarget>> ResolveAsync(
        OpenTarget target,
        CancellationToken cancellationToken);
}

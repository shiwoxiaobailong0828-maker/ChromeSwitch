using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IStartupCoordinator
{
    Task<StartupPlan> CreatePlanAsync(
        StartupInput input,
        bool shiftPressed,
        CancellationToken cancellationToken);
}

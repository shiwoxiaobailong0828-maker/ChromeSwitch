using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IBrowserLauncher
{
    OperationResult<ProcessLaunchResult> Launch(LaunchRequest request);
}

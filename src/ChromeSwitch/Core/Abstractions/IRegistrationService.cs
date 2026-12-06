using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IRegistrationService
{
    RegistrationStatus GetStatus(string currentExecutablePath);

    OperationResult<RegistrationSummary> Register(string currentExecutablePath);

    OperationResult<RegistrationSummary> Cleanup();
}

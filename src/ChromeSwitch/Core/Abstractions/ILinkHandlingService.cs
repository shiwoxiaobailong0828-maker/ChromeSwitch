using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface ILinkHandlingService
{
    Task<OperationResult<LinkCompletion>> CompleteSelectionAsync(
        PickerSession session,
        OpenTarget target,
        bool rememberHost,
        LaunchMode mode,
        CancellationToken cancellationToken);
}

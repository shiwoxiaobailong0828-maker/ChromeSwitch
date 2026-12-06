using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IUrlValidator
{
    OperationResult<ValidatedUrl> Validate(string? rawUrl);
}

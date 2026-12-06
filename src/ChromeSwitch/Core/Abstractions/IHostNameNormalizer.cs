using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IHostNameNormalizer
{
    OperationResult<string> NormalizeFromUri(Uri uri);

    OperationResult<string> NormalizeRuleHost(string? hostText);
}

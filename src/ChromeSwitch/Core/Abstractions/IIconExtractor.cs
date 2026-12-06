using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface IIconExtractor
{
    OperationResult<IconHandle> Extract(string executablePath, int preferredSize);
}

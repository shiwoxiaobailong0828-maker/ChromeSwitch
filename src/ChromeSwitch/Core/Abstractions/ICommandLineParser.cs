using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Abstractions;

public interface ICommandLineParser
{
    StartupInput Parse(string rawCommandLine, IReadOnlyList<string> arguments);
}

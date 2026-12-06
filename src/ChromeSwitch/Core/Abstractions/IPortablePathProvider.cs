namespace ChromeSwitch.Core.Abstractions;

public interface IPortablePathProvider
{
    string ExecutablePath { get; }

    string ConfigPath { get; }

    string RulesPath { get; }
}

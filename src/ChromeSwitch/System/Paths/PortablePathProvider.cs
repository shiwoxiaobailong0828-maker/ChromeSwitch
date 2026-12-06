using System.IO;
using ChromeSwitch.Core.Abstractions;

namespace ChromeSwitch.SystemLayer.Paths;

public sealed class PortablePathProvider : IPortablePathProvider
{
    public PortablePathProvider()
        : this(Environment.ProcessPath ?? throw new InvalidOperationException("无法定位当前程序路径。"))
    {
    }

    internal PortablePathProvider(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("程序路径不能为空。", nameof(executablePath));
        }

        ExecutablePath = Path.GetFullPath(executablePath);
        var directory = Path.GetDirectoryName(ExecutablePath) ??
            throw new InvalidOperationException("程序路径必须位于有效目录中。");
        ConfigPath = Path.Combine(directory, "config.json");
        RulesPath = Path.Combine(directory, "rules.json");
    }

    public string ExecutablePath { get; }

    public string ConfigPath { get; }

    public string RulesPath { get; }
}

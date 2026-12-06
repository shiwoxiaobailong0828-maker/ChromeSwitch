using System.Diagnostics;

namespace ChromeSwitch.SystemLayer.Processes;

internal interface IProcessStarter
{
    int Start(ProcessStartInfo startInfo);
}

internal sealed class DirectProcessStarter : IProcessStarter
{
    public int Start(ProcessStartInfo startInfo)
    {
        using var process = Process.Start(startInfo) ??
            throw new InvalidOperationException("操作系统未返回进程创建结果。");
        return process.Id;
    }
}

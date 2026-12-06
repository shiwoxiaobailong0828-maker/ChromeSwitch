using System.Diagnostics;
using ChromeSwitch.SystemLayer.Icons;
using ChromeSwitch.SystemLayer.Processes;

namespace ChromeSwitch.Tests.SystemLayerTests;

internal sealed class FakeProcessStarter : IProcessStarter
{
    public List<ProcessStartInfo> Requests { get; } = [];

    public Exception? Exception { get; set; }

    public int ProcessId { get; set; } = 4321;

    public int Start(ProcessStartInfo startInfo)
    {
        Requests.Add(startInfo);
        if (Exception is not null)
        {
            throw Exception;
        }

        return ProcessId;
    }
}

internal sealed class FakeNativeIconMethods : INativeIconMethods
{
    public IntPtr Large { get; set; } = new(101);

    public IntPtr Small { get; set; } = new(202);

    public uint Count { get; set; } = 1;

    public Exception? Exception { get; set; }

    public int Calls { get; private set; }

    public List<IntPtr> Destroyed { get; } = [];

    public uint ExtractIconEx(
        string path,
        int iconIndex,
        out IntPtr largeIcon,
        out IntPtr smallIcon,
        uint iconCount)
    {
        Calls++;
        if (Exception is not null)
        {
            throw Exception;
        }

        largeIcon = Large;
        smallIcon = Small;
        return Count;
    }

    public void DestroyIcon(IntPtr handle) => Destroyed.Add(handle);
}

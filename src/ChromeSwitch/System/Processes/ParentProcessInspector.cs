using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ChromeSwitch.Core.Abstractions;

namespace ChromeSwitch.SystemLayer.Processes;

internal sealed class ParentProcessInspector : IParentProcessInspector
{
    private const int ProcessBasicInformationClass = 0;

    public string? TryGetParentProcessName()
    {
        try
        {
            var info = new ProcessBasicInformation();
            var status = NtQueryInformationProcess(
                GetCurrentProcess(),
                ProcessBasicInformationClass,
                ref info,
                Marshal.SizeOf<ProcessBasicInformation>(),
                out _);
            if (status != 0)
            {
                return null;
            }

            var parentPid = info.InheritedFromUniqueProcessId.ToInt64();
            if (parentPid <= 0 || parentPid > int.MaxValue)
            {
                return null;
            }

            using var parent = Process.GetProcessById((int)parentPid);
            var name = parent.ProcessName?.Trim();
            if (string.IsNullOrWhiteSpace(name) ||
                string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "svchost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "ChromeSwitch", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return name;
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or Win32Exception or ExternalException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        ref ProcessBasicInformation processInformation,
        int processInformationLength,
        out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        internal IntPtr Reserved1;
        internal IntPtr PebBaseAddress;
        internal IntPtr Reserved2_0;
        internal IntPtr Reserved2_1;
        internal IntPtr UniqueProcessId;
        internal IntPtr InheritedFromUniqueProcessId;
    }
}

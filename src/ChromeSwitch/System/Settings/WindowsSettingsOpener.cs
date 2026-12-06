using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Processes;

namespace ChromeSwitch.SystemLayer.Settings;

public sealed class WindowsSettingsOpener : IWindowsSettingsOpener
{
    private const string DefaultAppsUri = "ms-settings:defaultapps";
    private readonly IProcessStarter _processStarter;

    public WindowsSettingsOpener()
        : this(new DirectProcessStarter())
    {
    }

    internal WindowsSettingsOpener(IProcessStarter processStarter)
    {
        _processStarter = processStarter ?? throw new ArgumentNullException(nameof(processStarter));
    }

    public OperationResult<bool> OpenDefaultApps()
    {
        try
        {
            _processStarter.Start(new ProcessStartInfo
            {
                FileName = DefaultAppsUri,
                UseShellExecute = true,
            });
            return OperationResult<bool>.Success(true);
        }
        catch (Exception exception) when (IsOpenException(exception))
        {
            return OperationResult<bool>.Failure(new UserError(
                "SETTINGS_OPEN_FAILED",
                "无法打开 Windows 默认应用设置页。"));
        }
    }

    private static bool IsOpenException(Exception exception)
    {
        return exception is Win32Exception or
            InvalidOperationException or
            UnauthorizedAccessException or
            SecurityException or
            ArgumentException;
    }
}

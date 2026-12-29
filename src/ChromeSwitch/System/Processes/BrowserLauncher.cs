using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using ChromeSwitch.SystemLayer.Files;
using ChromeSwitch.SystemLayer.Paths;

namespace ChromeSwitch.SystemLayer.Processes;

public sealed class BrowserLauncher : IBrowserLauncher
{
    private readonly IProcessStarter _processStarter;
    private readonly LocalPathValidator _pathValidator;
    private readonly IPortablePathProvider _pathProvider;
    private readonly IUrlValidator _urlValidator;

    public BrowserLauncher()
        : this(
            new DirectProcessStarter(),
            new PhysicalLocalFileSystem(),
            new PortablePathProvider(),
            new UrlValidator(new HostNameNormalizer()))
    {
    }

    internal BrowserLauncher(
        IProcessStarter processStarter,
        ILocalFileSystem fileSystem,
        IPortablePathProvider pathProvider,
        IUrlValidator urlValidator)
    {
        _processStarter = processStarter ?? throw new ArgumentNullException(nameof(processStarter));
        _pathValidator = new LocalPathValidator(fileSystem ??
            throw new ArgumentNullException(nameof(fileSystem)));
        _pathProvider = pathProvider ?? throw new ArgumentNullException(nameof(pathProvider));
        _urlValidator = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));
    }

    internal int OpenHandoff(ResolvedLaunchTarget target, Guid ticket)
    {
        if (target.Target.Kind != OpenTargetKind.ChromeProfile ||
            !TargetIdValidator.IsValid(target.Target.Id) ||
            !_pathValidator.TryGetLocalExecutable(target.ExecutablePath, out var chrome) ||
            IsCurrentExecutable(chrome))
            throw new InvalidOperationException();
        var marker = Path.Combine(Path.GetDirectoryName(_pathProvider.ExecutablePath)!, Companion.NativeBridge.Marker);
        if (!File.Exists(marker) || File.ReadAllText(marker) != Companion.NativeBridge.Page)
            throw new IOException();
        var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
        start.ArgumentList.Add($"--profile-directory={target.Target.Id}");
        start.ArgumentList.Add(new Uri(marker).AbsoluteUri + "#" + ticket.ToString("N"));
        return _processStarter.Start(start);
    }

    public OperationResult<ProcessLaunchResult> Launch(LaunchRequest request)
    {
        if (request is null ||
            !Enum.IsDefined(request.Mode) ||
            !Enum.IsDefined(request.Target.Target.Kind) ||
            !TargetIdValidator.IsValid(request.Target.Target.Id) ||
            (request.Target.Target.Kind == OpenTargetKind.OtherBrowser &&
             request.Mode == LaunchMode.Incognito))
        {
            return Failure("LAUNCH_INVALID", "浏览器启动请求无效。");
        }

        var validatedUrl = _urlValidator.Validate(request.Url.OriginalText);
        if (!validatedUrl.IsSuccess)
        {
            return Failure("LAUNCH_URL_INVALID", "目标网址未通过启动前复核。");
        }

        if (!_pathValidator.TryGetLocalExecutable(
                request.Target.ExecutablePath,
                out var executablePath) ||
            IsCurrentExecutable(executablePath))
        {
            return Failure("LAUNCH_TARGET_INVALID", "浏览器可执行文件无效或指向 ChromeSwitch 自身。");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executablePath) ??
                    throw new IOException("浏览器目录无效。"),
            };
            if (request.Target.Target.Kind == OpenTargetKind.ChromeProfile)
            {
                startInfo.ArgumentList.Add(
                    $"--profile-directory={request.Target.Target.Id}");
                if (request.Mode is LaunchMode.Incognito or LaunchMode.Private)
                {
                    startInfo.ArgumentList.Add("--incognito");
                }
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(request.Target.ProfileDirectory) &&
                    TargetIdValidator.IsValid(request.Target.ProfileDirectory))
                {
                    startInfo.ArgumentList.Add(
                        $"--profile-directory={request.Target.ProfileDirectory}");
                }

                if (request.Mode == LaunchMode.Private)
                {
                    if (!BrowserIncognitoSupport.TryGetPrivateSwitch(executablePath, out var privateSwitch))
                    {
                        return Failure("LAUNCH_MODE", "当前浏览器不支持无痕/隐私启动参数。");
                    }

                    startInfo.ArgumentList.Add(privateSwitch);
                }
            }

            startInfo.ArgumentList.Add(request.Url.OriginalText);
            return OperationResult<ProcessLaunchResult>.Success(
                new ProcessLaunchResult(_processStarter.Start(startInfo)));
        }
        catch (Exception exception) when (IsLaunchException(exception))
        {
            return Failure("LAUNCH_FAILED", "浏览器进程创建失败，未改用其他目标。");
        }
    }

    private bool IsCurrentExecutable(string executablePath)
    {
        return string.Equals(
            Path.GetFullPath(executablePath),
            Path.GetFullPath(_pathProvider.ExecutablePath),
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLaunchException(Exception exception)
    {
        return exception is Win32Exception or
            IOException or
            UnauthorizedAccessException or
            SecurityException or
            InvalidOperationException or
            ArgumentException;
    }

    private static OperationResult<ProcessLaunchResult> Failure(string code, string message)
    {
        return OperationResult<ProcessLaunchResult>.Failure(new UserError(code, message));
    }
}

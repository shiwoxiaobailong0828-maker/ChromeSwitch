using System.IO;
using System.Runtime.InteropServices;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Files;

namespace ChromeSwitch.SystemLayer.Icons;

internal interface INativeIconMethods
{
    uint ExtractIconEx(
        string path,
        int iconIndex,
        out IntPtr largeIcon,
        out IntPtr smallIcon,
        uint iconCount);

    void DestroyIcon(IntPtr handle);
}

internal sealed class WindowsIconMethods : INativeIconMethods
{
    public uint ExtractIconEx(
        string path,
        int iconIndex,
        out IntPtr largeIcon,
        out IntPtr smallIcon,
        uint iconCount)
    {
        return ExtractIconExW(path, iconIndex, out largeIcon, out smallIcon, iconCount);
    }

    public void DestroyIcon(IntPtr handle)
    {
        _ = DestroyIconNative(handle);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint ExtractIconExW(
        string file,
        int iconIndex,
        out IntPtr largeIcon,
        out IntPtr smallIcon,
        uint iconCount);

    [DllImport("user32.dll", EntryPoint = "DestroyIcon", SetLastError = true)]
    private static extern bool DestroyIconNative(IntPtr handle);
}

public sealed class NativeIconExtractor : IIconExtractor
{
    private readonly LocalPathValidator _pathValidator;
    private readonly INativeIconMethods _nativeMethods;

    public NativeIconExtractor()
        : this(new PhysicalLocalFileSystem(), new WindowsIconMethods())
    {
    }

    internal NativeIconExtractor(
        ILocalFileSystem fileSystem,
        INativeIconMethods nativeMethods)
    {
        _pathValidator = new LocalPathValidator(fileSystem ??
            throw new ArgumentNullException(nameof(fileSystem)));
        _nativeMethods = nativeMethods ?? throw new ArgumentNullException(nameof(nativeMethods));
    }

    public OperationResult<IconHandle> Extract(string executablePath, int preferredSize)
    {
        if (preferredSize <= 0 ||
            !_pathValidator.TryGetLocalExecutable(executablePath, out var normalizedPath))
        {
            return Failure("ICON_PATH_INVALID", "图标来源不是有效的本地可执行文件。");
        }

        var large = IntPtr.Zero;
        var small = IntPtr.Zero;
        try
        {
            var count = _nativeMethods.ExtractIconEx(
                normalizedPath,
                0,
                out large,
                out small,
                1);
            var selected = preferredSize <= 16 ? small : large;
            if (selected == IntPtr.Zero)
            {
                selected = selected == small ? large : small;
            }

            if (count == 0 || selected == IntPtr.Zero)
            {
                return Failure("ICON_EXTRACT_FAILED", "无法从本地可执行文件提取图标。");
            }

            var handle = new IconHandle(selected, _nativeMethods.DestroyIcon);
            if (selected == large)
            {
                large = IntPtr.Zero;
            }
            else
            {
                small = IntPtr.Zero;
            }

            return OperationResult<IconHandle>.Success(handle);
        }
        catch (Exception exception) when (
            exception is IOException or
            UnauthorizedAccessException or
            ArgumentException or
            ExternalException or
            InvalidOperationException)
        {
            return Failure("ICON_EXTRACT_FAILED", "提取本地图标时发生错误。");
        }
        finally
        {
            if (large != IntPtr.Zero)
            {
                _nativeMethods.DestroyIcon(large);
            }

            if (small != IntPtr.Zero)
            {
                _nativeMethods.DestroyIcon(small);
            }
        }
    }

    private static OperationResult<IconHandle> Failure(string code, string message)
    {
        return OperationResult<IconHandle>.Failure(new UserError(code, message));
    }
}

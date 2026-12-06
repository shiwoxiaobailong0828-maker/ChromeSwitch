using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ChromeSwitch.UI.Placement;

internal sealed record PixelPoint(int X, int Y);

internal sealed record PixelRect(int Left, int Top, int Right, int Bottom);

internal sealed record PixelSize(int Width, int Height);

internal static class PerMonitorWindowPlacer
{
    internal static PixelPoint CalculatePlacement(
        PixelPoint cursor,
        PixelRect workArea,
        PixelSize requestedSize,
        int offset)
    {
        var size = ClampSize(requestedSize, workArea);
        var x = cursor.X + offset;
        var y = cursor.Y + offset;
        if (x + size.Width > workArea.Right)
        {
            x = cursor.X - offset - size.Width;
        }

        if (y + size.Height > workArea.Bottom)
        {
            y = cursor.Y - offset - size.Height;
        }

        return ClampPosition(new PixelPoint(x, y), workArea, size);
    }

    internal static PixelPoint ClampPosition(
        PixelPoint position,
        PixelRect workArea,
        PixelSize requestedSize)
    {
        var size = ClampSize(requestedSize, workArea);
        return new PixelPoint(
            Math.Max(workArea.Left, Math.Min(position.X, workArea.Right - size.Width)),
            Math.Max(workArea.Top, Math.Min(position.Y, workArea.Bottom - size.Height)));
    }

    internal static void Place(Window window) => Apply(window, initialPlacement: true);

    internal static void PlaceOnCurrentMonitor(Window window) => Apply(window, initialPlacement: false);

    internal static IntPtr GetCurrentMonitor(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        return handle == IntPtr.Zero
            ? IntPtr.Zero
            : MonitorFromWindow(handle, MonitorDefaultToNearest);
    }

    private static void Apply(Window window, bool initialPlacement)
    {
        ArgumentNullException.ThrowIfNull(window);
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        NativePoint cursor = default;
        if (initialPlacement && !GetCursorPos(out cursor))
        {
            return;
        }

        var monitor = initialPlacement
            ? MonitorFromPoint(cursor, MonitorDefaultToNearest)
            : MonitorFromWindow(handle, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero || !TryGetWorkArea(monitor, out var work, out var dpi))
        {
            return;
        }

        var scale = dpi / 96.0;
        window.UpdateLayout();
        var workWidth = work.Right - work.Left;
        var workHeight = work.Bottom - work.Top;
        window.MaxWidth = workWidth / scale;
        window.MaxHeight = workHeight / scale;
        window.MinWidth = Math.Min(window.MinWidth, window.MaxWidth);
        window.MinHeight = Math.Min(window.MinHeight, window.MaxHeight);
        window.UpdateLayout();
        var widthDip = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        var heightDip = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        var pixelSize = ClampSize(new PixelSize(
            Math.Max(1, (int)Math.Ceiling(widthDip * scale)),
            Math.Max(1, (int)Math.Ceiling(heightDip * scale))), work);
        PixelPoint position;
        if (initialPlacement)
        {
            position = CalculatePlacement(
                new PixelPoint(cursor.X, cursor.Y),
                work,
                pixelSize,
                (int)Math.Ceiling(16 * scale));
        }
        else
        {
            if (!GetWindowRect(handle, out var current))
            {
                return;
            }

            position = ClampPosition(
                new PixelPoint(current.Left, current.Top),
                work,
                pixelSize);
        }

        SetWindowPos(
            handle,
            IntPtr.Zero,
            position.X,
            position.Y,
            pixelSize.Width,
            pixelSize.Height,
            PositionFlags);
    }

    private static PixelSize ClampSize(PixelSize size, PixelRect work)
    {
        return new PixelSize(
            Math.Min(size.Width, work.Right - work.Left),
            Math.Min(size.Height, work.Bottom - work.Top));
    }

    private static bool TryGetWorkArea(IntPtr monitor, out PixelRect work, out uint dpi)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            work = new PixelRect(0, 0, 0, 0);
            dpi = 96;
            return false;
        }

        dpi = 96;
        if (GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0 && dpiX > 0)
        {
            dpi = dpiX;
        }

        work = new PixelRect(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
        return true;
    }

    private const uint MonitorDefaultToNearest = 2;
    private const uint PositionFlags = 0x0004 | 0x0010;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(
        IntPtr monitor,
        int dpiType,
        out uint dpiX,
        out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr window,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        internal int X;
        internal int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal NativeRect Monitor;
        internal NativeRect Work;
        internal uint Flags;
    }
}

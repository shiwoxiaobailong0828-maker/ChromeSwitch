using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ChromeSwitch.Core.Abstractions;

namespace ChromeSwitch.UI.Imaging;

internal static class IconImageLoader
{
    internal static ImageSource? Load(
        IIconExtractor extractor,
        string executablePath,
        int preferredSize)
    {
        ArgumentNullException.ThrowIfNull(extractor);
        var result = extractor.Extract(executablePath, preferredSize);
        if (!result.IsSuccess)
        {
            return null;
        }

        try
        {
            using var handle = result.Value!;
            var image = global::System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                handle.Value,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception exception) when (
            exception is IOException or
            UnauthorizedAccessException or
            ArgumentException or
            InvalidOperationException or
            System.Runtime.InteropServices.ExternalException or
            System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}

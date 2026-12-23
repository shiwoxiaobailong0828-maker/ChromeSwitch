using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ChromeSwitch.SystemLayer.Files;

namespace ChromeSwitch.UI.Imaging;

internal sealed class AvatarImageLoader
{
    private const long MaxAvatarBytes = 8L * 1024 * 1024;
    private readonly ILocalFileSystem _fileSystem;

    internal AvatarImageLoader()
        : this(new PhysicalLocalFileSystem())
    {
    }

    internal AvatarImageLoader(ILocalFileSystem fileSystem)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    internal Task<ImageSource?> LoadAsync(string? path, double dpiScale = 1)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        return Task.Run(() => Load(path, dpiScale));
    }

    private ImageSource? Load(string path, double dpiScale)
    {
        try
        {
            if (!LocalPathValidator.TryNormalizeLocalPath(path, out var fullPath) ||
                _fileSystem.GetDriveType(fullPath) == DriveType.Network ||
                _fileSystem.GetFileLength(fullPath) > MaxAvatarBytes)
            {
                return null;
            }

            using var stream = _fileSystem.OpenRead(fullPath, FileShare.ReadWrite | FileShare.Delete);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = Math.Max(1, (int)Math.Ceiling(96 * dpiScale));
            bitmap.DecodePixelHeight = Math.Max(1, (int)Math.Ceiling(96 * dpiScale));
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception exception) when (
            exception is IOException or
            UnauthorizedAccessException or
            ArgumentException or
            NotSupportedException or
            FileFormatException or
            InvalidOperationException)
        {
            return null;
        }
    }
}

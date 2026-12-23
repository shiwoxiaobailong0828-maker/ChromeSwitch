using System.IO;
using System.Security;
using ChromeSwitch.Core.Abstractions;

namespace ChromeSwitch.SystemLayer.Paths;

internal sealed class PortableDirectoryProbe : IPortableDirectoryProbe
{
    private readonly string _directoryPath;

    internal PortableDirectoryProbe(IPortablePathProvider pathProvider)
    {
        ArgumentNullException.ThrowIfNull(pathProvider);
        _directoryPath = Path.GetDirectoryName(pathProvider.ExecutablePath) ?? string.Empty;
    }

    public bool IsWritable()
    {
        if (string.IsNullOrWhiteSpace(_directoryPath) || !Directory.Exists(_directoryPath))
        {
            return false;
        }

        var probePath = Path.Combine(_directoryPath, $".cs-probe-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(
                probePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose))
            {
                stream.WriteByte(0);
            }

            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
        {
            return false;
        }
    }
}

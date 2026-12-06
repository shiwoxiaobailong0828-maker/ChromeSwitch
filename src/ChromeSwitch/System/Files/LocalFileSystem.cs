using System.IO;

namespace ChromeSwitch.SystemLayer.Files;

internal interface ILocalFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    DriveType GetDriveType(string path);

    long GetFileLength(string path);

    FileAttributes GetAttributes(string path);

    string? ResolveLinkTarget(string path);

    Stream OpenRead(string path, FileShare share);
}

internal sealed class PhysicalLocalFileSystem : ILocalFileSystem
{
    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public DriveType GetDriveType(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath) ??
            throw new IOException("无法确定路径所在驱动器。");
        return new DriveInfo(root).DriveType;
    }

    public long GetFileLength(string path) => new FileInfo(path).Length;

    public FileAttributes GetAttributes(string path) => File.GetAttributes(path);

    public string? ResolveLinkTarget(string path)
    {
        FileSystemInfo info = Directory.Exists(path)
            ? new DirectoryInfo(path)
            : new FileInfo(path);
        return info.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
    }

    public Stream OpenRead(string path, FileShare share)
    {
        return new FileStream(path, FileMode.Open, FileAccess.Read, share);
    }
}

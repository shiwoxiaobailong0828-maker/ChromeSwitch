using System.IO;

namespace ChromeSwitch.SystemLayer.Files;

internal sealed class LocalPathValidator
{
    private readonly ILocalFileSystem _fileSystem;

    internal LocalPathValidator(ILocalFileSystem fileSystem)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    internal bool TryGetLocalExecutable(
        string? candidate,
        out string normalizedPath,
        string? requiredFileName = null)
    {
        if (!TryNormalizeLocalPath(candidate, out normalizedPath) ||
            !normalizedPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            (requiredFileName is not null &&
             !string.Equals(
                 Path.GetFileName(normalizedPath),
                 requiredFileName,
                 StringComparison.OrdinalIgnoreCase)))
        {
            normalizedPath = string.Empty;
            return false;
        }

        try
        {
            if (_fileSystem.GetDriveType(normalizedPath) == DriveType.Network ||
                !_fileSystem.FileExists(normalizedPath))
            {
                normalizedPath = string.Empty;
                return false;
            }

            if ((_fileSystem.GetAttributes(normalizedPath) & FileAttributes.ReparsePoint) != 0)
            {
                var finalTarget = _fileSystem.ResolveLinkTarget(normalizedPath);
                if (!TryNormalizeLocalPath(finalTarget, out var resolvedPath) ||
                    !resolvedPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    _fileSystem.GetDriveType(resolvedPath) == DriveType.Network ||
                    !_fileSystem.FileExists(resolvedPath))
                {
                    normalizedPath = string.Empty;
                    return false;
                }

                normalizedPath = resolvedPath;
            }

            if (requiredFileName is not null &&
                !string.Equals(
                    Path.GetFileName(normalizedPath),
                    requiredFileName,
                    StringComparison.OrdinalIgnoreCase))
            {
                normalizedPath = string.Empty;
                return false;
            }

            return true;
        }
        catch (Exception exception) when (IsPathException(exception))
        {
            normalizedPath = string.Empty;
            return false;
        }
    }

    internal bool TryGetLocalDirectory(string? candidate, out string normalizedPath)
    {
        if (!TryNormalizeLocalPath(candidate, out normalizedPath))
        {
            normalizedPath = string.Empty;
            return false;
        }

        try
        {
            if (_fileSystem.GetDriveType(normalizedPath) == DriveType.Network ||
                !_fileSystem.DirectoryExists(normalizedPath))
            {
                normalizedPath = string.Empty;
                return false;
            }

            return true;
        }
        catch (Exception exception) when (IsPathException(exception))
        {
            normalizedPath = string.Empty;
            return false;
        }
    }

    internal static bool TryNormalizeLocalPath(string? candidate, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(candidate) ||
            candidate.Any(character => character < 0x20 || character == 0x7f) ||
            candidate.IndexOfAny(['*', '?']) >= 0 ||
            candidate[0] is '\\' or '/')
        {
            return false;
        }

        try
        {
            if (!Path.IsPathFullyQualified(candidate))
            {
                return false;
            }

            var fullPath = Path.GetFullPath(candidate);
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(root) ||
                root.Length < 3 ||
                !char.IsAsciiLetter(root[0]) ||
                root[1] != ':')
            {
                return false;
            }

            normalizedPath = fullPath;
            return true;
        }
        catch (Exception exception) when (IsPathException(exception))
        {
            return false;
        }
    }

    internal static bool IsWithin(string candidate, string parent)
    {
        var fullCandidate = Path.GetFullPath(candidate);
        var fullParent = Path.GetFullPath(parent);
        var parentWithSeparator = Path.EndsInDirectorySeparator(fullParent)
            ? fullParent
            : fullParent + Path.DirectorySeparatorChar;
        return string.Equals(fullCandidate, fullParent, StringComparison.OrdinalIgnoreCase) ||
               fullCandidate.StartsWith(parentWithSeparator, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPathException(Exception exception)
    {
        return exception is IOException or
            UnauthorizedAccessException or
            ArgumentException or
            NotSupportedException or
            System.Security.SecurityException;
    }
}

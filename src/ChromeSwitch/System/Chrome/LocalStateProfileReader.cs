using System.IO;
using System.Security;
using System.Text.Json;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Files;

namespace ChromeSwitch.SystemLayer.Chrome;

public sealed class LocalStateProfileReader : IChromeProfileReader
{
    private const long MaxLocalStateBytes = 16L * 1024 * 1024;
    private const long MaxAvatarBytes = 8L * 1024 * 1024;
    private readonly string _userDataRoot;
    private readonly string _localStatePath;
    private readonly ILocalFileSystem _fileSystem;

    public LocalStateProfileReader()
        : this(CreateDefaultUserDataRoot(), new PhysicalLocalFileSystem())
    {
    }

    internal LocalStateProfileReader(
        string userDataRoot,
        ILocalFileSystem fileSystem)
    {
        if (string.IsNullOrWhiteSpace(userDataRoot))
        {
            throw new ArgumentException("Chrome User Data 路径不能为空。", nameof(userDataRoot));
        }

        _userDataRoot = Path.GetFullPath(userDataRoot);
        _localStatePath = Path.Combine(_userDataRoot, "Local State");
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    public Task<CatalogReadResult<ChromeProfile>> ReadAsync(
        ChromeInstallation installation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(installation);
        return Task.Run(() => Read(cancellationToken), cancellationToken);
    }

    private CatalogReadResult<ChromeProfile> Read(CancellationToken cancellationToken)
    {
        try
        {
            var pathValidator = new LocalPathValidator(_fileSystem);
            if (!pathValidator.TryGetLocalDirectory(_userDataRoot, out _) ||
                !HasSafeDirectoryChain(_userDataRoot))
            {
                return Failure("LOCAL_STATE_IO", "Chrome User Data 目录不存在、不是本地目录或包含重解析跳转。");
            }

            var localState = ResolveContainedFile(
                _userDataRoot,
                _localStatePath,
                MaxLocalStateBytes,
                requireDirectParent: true,
                share: FileShare.ReadWrite | FileShare.Delete);
            if (localState is null)
            {
                return Failure("LOCAL_STATE_IO", "无法安全读取固定位置的 Local State。");
            }

            byte[] bytes;
            using (var stream = _fileSystem.OpenRead(localState, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = ReadLimited(stream, MaxLocalStateBytes);
            }

            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64,
            });
            return ReadProfiles(json.RootElement, cancellationToken);
        }
        catch (JsonException)
        {
            return Failure("LOCAL_STATE_JSON", "Local State 的 JSON 内容损坏。");
        }
        catch (Exception exception) when (IsReadException(exception))
        {
            return Failure("LOCAL_STATE_IO", "Local State 不存在、过大或无法读取。");
        }
    }

    private CatalogReadResult<ChromeProfile> ReadProfiles(
        JsonElement root,
        CancellationToken cancellationToken)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            HasDuplicateKnown(root, "profile") ||
            !root.TryGetProperty("profile", out var profileElement) ||
            profileElement.ValueKind != JsonValueKind.Object ||
            HasDuplicateKnown(profileElement, "info_cache") ||
            !profileElement.TryGetProperty("info_cache", out var cache) ||
            cache.ValueKind != JsonValueKind.Object)
        {
            return Failure("LOCAL_STATE_SCHEMA", "Local State 缺少有效的 profile.info_cache。");
        }

        var profiles = new List<ChromeProfile>();
        var warnings = new List<UserError>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in cache.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!seen.Add(entry.Name))
            {
                warnings.Add(Warning("PROFILE_INVALID", "发现重复 Profile 键名，已跳过重复项。"));
                continue;
            }

            var entryWarnings = new List<UserError>();
            if (!TryReadEntry(entry, out var profile, entryWarnings))
            {
                warnings.AddRange(entryWarnings);
                continue;
            }

            profiles.Add(profile!);
            warnings.AddRange(entryWarnings);
        }

        return CatalogReadResult<ChromeProfile>.Success(profiles, warnings);
    }

    private bool TryReadEntry(
        JsonProperty entry,
        out ChromeProfile? profile,
        List<UserError> warnings)
    {
        profile = null;
        if (entry.Value.ValueKind != JsonValueKind.Object ||
            HasDuplicateKnown(
                entry.Value,
                "name",
                "user_name",
                "gaia_name",
                "gaia_picture_file_name") ||
            !TargetIdValidator.IsValid(entry.Name) ||
            !TryReadString(entry.Value, "name", out var name) ||
            !TryReadString(entry.Value, "user_name", out var userName) ||
            !TryReadString(entry.Value, "gaia_name", out var gaiaName) ||
            !TryReadString(entry.Value, "gaia_picture_file_name", out var avatarName))
        {
            warnings.Add(Warning("PROFILE_INVALID", "一个 Profile 条目结构或 ID 无效，已跳过。"));
            return false;
        }

        string profileDirectory;
        try
        {
            profileDirectory = Path.GetFullPath(Path.Combine(_userDataRoot, entry.Name));
            if (!string.Equals(
                    Path.GetDirectoryName(profileDirectory),
                    _userDataRoot,
                    StringComparison.OrdinalIgnoreCase) ||
                _fileSystem.GetDriveType(profileDirectory) == DriveType.Network ||
                !_fileSystem.DirectoryExists(profileDirectory))
            {
                warnings.Add(Warning("PROFILE_INVALID", "一个 Profile 目录不存在或路径越界，已跳过。"));
                return false;
            }

            if ((_fileSystem.GetAttributes(profileDirectory) & FileAttributes.ReparsePoint) != 0)
            {
                var target = _fileSystem.ResolveLinkTarget(profileDirectory);
                if (target is null ||
                    !PathsEqual(Path.GetFullPath(target), profileDirectory))
                {
                    warnings.Add(Warning("PROFILE_INVALID", "一个 Profile 目录包含越界重解析链接，已跳过。"));
                    return false;
                }
            }
        }
        catch (Exception exception) when (IsReadException(exception))
        {
            warnings.Add(Warning("PROFILE_INVALID", "一个 Profile 目录无法读取，已跳过。"));
            return false;
        }

        var displayName = NonEmpty(name) ? name : entry.Name;
        if (!NonEmpty(name))
        {
            warnings.Add(Warning("PROFILE_NAME_FALLBACK", "一个 Profile 缺少显示名称，已使用目录 ID。"));
        }

        var subtitle = NonEmpty(userName)
            ? userName
            : NonEmpty(gaiaName)
                ? gaiaName
                : null;
        string? avatar = null;
        if (avatarName is not null)
        {
            avatar = ResolveAvatar(profileDirectory, avatarName);
            if (avatar is null)
            {
                warnings.Add(Warning("PROFILE_AVATAR_INVALID", "一个 Profile 头像不可用，已使用降级头像。"));
            }
        }

        uint? highlightColorArgb = null;
        if (entry.Value.TryGetProperty("profile_highlight_color", out var colorElement) &&
            colorElement.ValueKind == JsonValueKind.Number &&
            colorElement.TryGetInt32(out var signedArgb))
        {
            highlightColorArgb = unchecked((uint)signedArgb);
        }

        profile = new ChromeProfile(entry.Name, displayName!, subtitle, avatar, highlightColorArgb);
        return true;
    }

    private string? ResolveAvatar(string profileDirectory, string avatarName)
    {
        if (!TargetIdValidator.IsValid(avatarName))
        {
            return null;
        }

        try
        {
            var avatarPath = Path.GetFullPath(Path.Combine(profileDirectory, avatarName));
            return ResolveContainedFile(
                profileDirectory,
                avatarPath,
                MaxAvatarBytes,
                requireDirectParent: true);
        }
        catch (Exception exception) when (IsReadException(exception))
        {
            return null;
        }
    }

    private string? ResolveContainedFile(
        string containingDirectory,
        string path,
        long maximumBytes,
        bool requireDirectParent,
        FileShare share = FileShare.Read)
    {
        var fullPath = Path.GetFullPath(path);
        var fullDirectory = Path.GetFullPath(containingDirectory);
        if (!IsWithin(fullPath, fullDirectory) ||
            (requireDirectParent &&
             !PathsEqual(Path.GetDirectoryName(fullPath), fullDirectory)) ||
            _fileSystem.GetDriveType(fullPath) == DriveType.Network ||
            !_fileSystem.FileExists(fullPath))
        {
            return null;
        }

        var finalPath = fullPath;
        var attributes = _fileSystem.GetAttributes(fullPath);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            var target = _fileSystem.ResolveLinkTarget(fullPath);
            if (target is null)
            {
                return null;
            }

            finalPath = Path.GetFullPath(target);
            if (!IsWithin(finalPath, fullDirectory) ||
                PathsEqual(finalPath, fullDirectory) ||
                _fileSystem.GetDriveType(finalPath) == DriveType.Network ||
                !_fileSystem.FileExists(finalPath) ||
                (_fileSystem.GetAttributes(finalPath) & FileAttributes.ReparsePoint) != 0)
            {
                return null;
            }
        }

        if (_fileSystem.GetFileLength(finalPath) > maximumBytes)
        {
            return null;
        }

        using (_fileSystem.OpenRead(finalPath, share))
        {
        }

        return finalPath;
    }

    private bool HasSafeDirectoryChain(string directory)
    {
        var current = Path.GetFullPath(directory);
        while (true)
        {
            if (_fileSystem.GetDriveType(current) == DriveType.Network ||
                !_fileSystem.DirectoryExists(current))
            {
                return false;
            }

            if ((_fileSystem.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                var target = _fileSystem.ResolveLinkTarget(current);
                if (target is null || !PathsEqual(Path.GetFullPath(target), current))
                {
                    return false;
                }
            }

            var parent = Directory.GetParent(current);
            if (parent is null)
            {
                return true;
            }

            current = parent.FullName;
        }
    }

    private static byte[] ReadLimited(Stream stream, long maximumBytes)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = stream.Read(chunk, 0, chunk.Length);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > maximumBytes)
            {
                throw new IOException("文件超过大小限制。");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static bool TryReadString(
        JsonElement item,
        string propertyName,
        out string? value)
    {
        value = null;
        if (!item.TryGetProperty(propertyName, out var property) ||
            property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString();
        return true;
    }

    private static bool HasDuplicateKnown(JsonElement item, params string[] names)
    {
        var known = new HashSet<string>(names, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return item.EnumerateObject().Any(property =>
            known.Contains(property.Name) && !seen.Add(property.Name));
    }

    private static bool IsWithin(string candidate, string parent)
    {
        var prefix = Path.EndsInDirectorySeparator(parent)
            ? parent
            : parent + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool PathsEqual(string? first, string second)
    {
        return first is not null &&
               string.Equals(
                   Path.TrimEndingDirectorySeparator(first),
                   Path.TrimEndingDirectorySeparator(second),
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool NonEmpty(string? value) => !string.IsNullOrWhiteSpace(value);

    private static UserError Warning(string code, string message) => new(code, message);

    private static CatalogReadResult<ChromeProfile> Failure(string code, string message)
    {
        return CatalogReadResult<ChromeProfile>.Failure(new UserError(code, message));
    }

    private static string CreateDefaultUserDataRoot()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            throw new InvalidOperationException("无法确定当前用户的 Local AppData 目录。");
        }

        return Path.Combine(localAppData, "Google", "Chrome", "User Data");
    }

    private static bool IsReadException(Exception exception)
    {
        return exception is IOException or
            UnauthorizedAccessException or
            SecurityException or
            ArgumentException or
            NotSupportedException or
            InvalidOperationException;
    }
}

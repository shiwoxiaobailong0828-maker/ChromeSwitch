using System.Globalization;
using System.IO;
using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Persistence;

internal interface IAtomicFileSystem
{
    bool FileExists(string path);

    Stream CreateNew(string path);

    void FlushToDisk(Stream stream);

    void Replace(string source, string target, string backup);

    void Move(string source, string target, bool overwrite);

    void DeleteFile(string path);

    string[] GetFiles(string directory, string pattern);

    DateTimeOffset GetLastWriteTimeUtc(string path);
}

internal sealed class PhysicalAtomicFileSystem : IAtomicFileSystem
{
    public bool FileExists(string path) => File.Exists(path);

    public Stream CreateNew(string path)
    {
        return new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);
    }

    public void FlushToDisk(Stream stream)
    {
        if (stream is not FileStream fileStream)
        {
            throw new IOException("临时文件流不支持落盘。");
        }

        fileStream.Flush(flushToDisk: true);
    }

    public void Replace(string source, string target, string backup)
    {
        File.Replace(source, target, backup, ignoreMetadataErrors: true);
    }

    public void Move(string source, string target, bool overwrite)
    {
        File.Move(source, target, overwrite);
    }

    public void DeleteFile(string path) => File.Delete(path);

    public string[] GetFiles(string directory, string pattern)
    {
        return Directory.GetFiles(directory, pattern);
    }

    public DateTimeOffset GetLastWriteTimeUtc(string path)
    {
        return File.GetLastWriteTimeUtc(path);
    }
}

internal sealed class AtomicJsonFileStore
{
    private static readonly TimeSpan ResidueAge = TimeSpan.FromHours(24);
    private readonly string _targetPath;
    private readonly string _fileName;
    private readonly IAtomicFileSystem _fileSystem;

    internal AtomicJsonFileStore(string targetPath)
        : this(targetPath, new PhysicalAtomicFileSystem())
    {
    }

    internal AtomicJsonFileStore(
        string targetPath,
        IAtomicFileSystem fileSystem)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetPath);
        _targetPath = Path.GetFullPath(targetPath);
        _fileName = Path.GetFileName(_targetPath);
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    internal OperationResult<bool> Write(
        JsonObject document,
        Func<UserError?> verifyReplacement)
    {
        ArgumentNullException.ThrowIfNull(document);
        return WriteBytes(
            () => JsonSerializer.SerializeToUtf8Bytes(
                document,
                new JsonSerializerOptions { WriteIndented = true }),
            verifyReplacement);
    }

    internal OperationResult<bool> Write(
        RuleWriteDocument document,
        Func<UserError?> verifyReplacement)
    {
        ArgumentNullException.ThrowIfNull(document);
        return WriteBytes(document.ToUtf8Bytes, verifyReplacement);
    }

    private OperationResult<bool> WriteBytes(
        Func<byte[]> serialize,
        Func<UserError?> verifyReplacement)
    {
        ArgumentNullException.ThrowIfNull(serialize);
        ArgumentNullException.ThrowIfNull(verifyReplacement);
        CleanupOldResidue();

        var suffix = $"{Environment.ProcessId}.{Guid.NewGuid():N}";
        var directory = Path.GetDirectoryName(_targetPath)!;
        var temporaryPath = Path.Combine(directory, $".{_fileName}.{suffix}.tmp");
        var backupPath = Path.Combine(directory, $".{_fileName}.{suffix}.bak");
        var hadTarget = _fileSystem.FileExists(_targetPath);
        var replacementStarted = false;
        var replacementCompleted = false;

        try
        {
            var bytes = serialize();
            using (var stream = _fileSystem.CreateNew(temporaryPath))
            {
                stream.Write(bytes);
                _fileSystem.FlushToDisk(stream);
            }

            replacementStarted = true;
            if (hadTarget)
            {
                _fileSystem.Replace(temporaryPath, _targetPath, backupPath);
            }
            else
            {
                _fileSystem.Move(temporaryPath, _targetPath, overwrite: false);
            }

            replacementCompleted = true;
            var verificationError = verifyReplacement();
            if (verificationError is not null)
            {
                return RestoreAfterInvalidReplacement(
                    hadTarget,
                    backupPath,
                    verificationError);
            }

            TryDelete(backupPath);
            return OperationResult<bool>.Success(true);
        }
        catch (Exception exception) when (IsFileOperationException(exception))
        {
            // Replace/Move 可能已经落盘后才报告异常，不能只靠正常返回后的布尔值判断现场。
            if (replacementCompleted ||
                (replacementStarted && ReplacementMayBeVisible(
                    hadTarget,
                    temporaryPath,
                    backupPath)))
            {
                return RestoreAfterInvalidReplacement(
                    hadTarget,
                    backupPath,
                    new UserError(
                        "JSON_VERIFY",
                        $"{_fileName} 替换后校验失败。"));
            }

            return OperationResult<bool>.Failure(new UserError(
                "JSON_WRITE",
                $"无法安全写入 {_fileName}，原文件未被替换。"));
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    private bool ReplacementMayBeVisible(
        bool hadTarget,
        string temporaryPath,
        string backupPath)
    {
        try
        {
            if (hadTarget)
            {
                return _fileSystem.FileExists(backupPath) ||
                       !_fileSystem.FileExists(temporaryPath);
            }

            return _fileSystem.FileExists(_targetPath) &&
                   !_fileSystem.FileExists(temporaryPath);
        }
        catch (Exception exception) when (IsFileOperationException(exception))
        {
            // 状态不明时按可能已经替换处理，优先尝试恢复而不是误报原文件未变。
            return true;
        }
    }

    private OperationResult<bool> RestoreAfterInvalidReplacement(
        bool hadTarget,
        string backupPath,
        UserError verificationError)
    {
        try
        {
            if (hadTarget)
            {
                if (!_fileSystem.FileExists(backupPath))
                {
                    throw new IOException("替换前备份不存在。");
                }

                _fileSystem.Move(backupPath, _targetPath, overwrite: true);
            }
            else if (_fileSystem.FileExists(_targetPath))
            {
                _fileSystem.DeleteFile(_targetPath);
            }
        }
        catch (Exception exception) when (IsFileOperationException(exception))
        {
            var residue = hadTarget
                ? "已保留备份现场供人工处理"
                : "新建文件仍可能存在，请检查该便携目录";
            return OperationResult<bool>.Failure(new UserError(
                "JSON_RESTORE_FAILED",
                $"{_fileName} 校验失败且未能恢复，{residue}。"));
        }

        return OperationResult<bool>.Failure(new UserError(
            verificationError.Code,
            $"{_fileName} 未通过写入校验，已恢复原状态。"));
    }

    private void CleanupOldResidue()
    {
        var directory = Path.GetDirectoryName(_targetPath)!;
        CleanupOldResidue(directory, ".tmp");
        CleanupOldResidue(directory, ".bak");
    }

    private void CleanupOldResidue(string directory, string extension)
    {
        string[] files;
        try
        {
            files = _fileSystem.GetFiles(directory, $".{_fileName}.*{extension}");
        }
        catch (Exception exception) when (IsFileOperationException(exception))
        {
            return;
        }

        foreach (var file in files)
        {
            if (!IsOwnedResidue(file, extension))
            {
                continue;
            }

            try
            {
                if (DateTimeOffset.UtcNow - _fileSystem.GetLastWriteTimeUtc(file) >
                    ResidueAge)
                {
                    _fileSystem.DeleteFile(file);
                }
            }
            catch (Exception exception) when (IsFileOperationException(exception))
            {
                // 单个陈旧残留不阻止正式文件保存。
            }
        }
    }

    private bool IsOwnedResidue(string path, string extension)
    {
        var name = Path.GetFileName(path);
        var prefix = $".{_fileName}.";
        if (!name.StartsWith(prefix, StringComparison.Ordinal) ||
            !name.EndsWith(extension, StringComparison.Ordinal))
        {
            return false;
        }

        var middle = name[prefix.Length..^extension.Length].Split('.');
        return middle.Length == 2 &&
               int.TryParse(
                   middle[0],
                   NumberStyles.None,
                   CultureInfo.InvariantCulture,
                   out var processId) &&
               processId > 0 &&
               Guid.TryParseExact(middle[1], "N", out _);
    }

    private void TryDelete(string path)
    {
        try
        {
            if (_fileSystem.FileExists(path))
            {
                _fileSystem.DeleteFile(path);
            }
        }
        catch (Exception exception) when (IsFileOperationException(exception))
        {
            // 已验证的正式文件优先，残留仅由后续锁内清理处理。
        }
    }

    private static bool IsFileOperationException(Exception exception)
    {
        return exception is IOException or
            UnauthorizedAccessException or
            SecurityException or
            NotSupportedException or
            ArgumentException or
            InvalidOperationException or
            JsonException;
    }
}

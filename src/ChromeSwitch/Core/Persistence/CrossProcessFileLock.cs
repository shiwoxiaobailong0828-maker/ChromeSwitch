using System.IO;
using System.Security.Cryptography;
using System.Text;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.Core.Persistence;

internal sealed class CrossProcessFileLock
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private readonly string _fileName;
    private readonly string _mutexName;

    internal CrossProcessFileLock(string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        _fileName = Path.GetFileName(filePath);
        var normalizedPath = Path.GetFullPath(filePath).ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath));
        _mutexName = $"Local\\ChromeSwitch.Json.{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    internal string MutexName => _mutexName;

    internal OperationResult<T> Run<T>(Func<OperationResult<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, _mutexName);
        }
        catch (Exception exception) when (IsLockException(exception))
        {
            return LockFailure<T>("LOCK_FAILED", $"无法创建 {_fileName} 的跨进程文件锁。");
        }

        var ownsLock = false;
        try
        {
            try
            {
                ownsLock = mutex.WaitOne(Timeout);
            }
            catch (AbandonedMutexException)
            {
                ownsLock = true;
            }

            if (!ownsLock)
            {
                mutex.Dispose();
                return LockFailure<T>(
                    "LOCK_TIMEOUT",
                    $"等待 {_fileName} 的文件锁超时，请稍后重试。");
            }
        }
        catch (Exception exception) when (IsLockException(exception))
        {
            mutex.Dispose();
            return LockFailure<T>("LOCK_FAILED", $"无法取得 {_fileName} 的跨进程文件锁。");
        }

        try
        {
            return action();
        }
        finally
        {
            if (ownsLock)
            {
                mutex.ReleaseMutex();
            }

            mutex.Dispose();
        }
    }

    private static bool IsLockException(Exception exception)
    {
        return exception is UnauthorizedAccessException or
            IOException or
            System.Security.SecurityException or
            ArgumentException;
    }

    private static OperationResult<T> LockFailure<T>(
        string code,
        string message)
    {
        return OperationResult<T>.Failure(new UserError(code, message));
    }
}

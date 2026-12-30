using System.Diagnostics;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using ChromeSwitch.SystemLayer.Files;
using ChromeSwitch.Updates;

namespace ChromeSwitch.SystemLayer.Updates;

internal static class PortableUpdate
{
    private const string RestartKey = "CHROMESWITCH_UPDATE_RESTART";

    internal static Version Current { get; } =
        new(typeof(PortableUpdate).Assembly.GetName().Version!.ToString(3));

    internal static async Task DownloadAndInstallAsync(GitHubReleaseClient client, Release release,
        IProgress<int> progress, Action installing, CancellationToken token)
    {
        var exe = Environment.ProcessPath;
        if (!new LocalPathValidator(new PhysicalLocalFileSystem()).TryGetLocalExecutable(exe, out var path) ||
            !string.Equals(path, exe, StringComparison.OrdinalIgnoreCase) ||
            File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new UpdateException("请在本地可写目录中使用便携版程序。");

        var id = Guid.NewGuid();
        string staged = path + $".{id:N}.tmp";
        // Reserve this installation across independently opened management windows.
        using var gate = new FileStream(path + ".update.lock", FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        if (FileVersion(path) != Current || release.Version <= Current)
            throw new UpdateException("版本已变化，请重新打开管理中心后检查。");

        var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            await using (output)
            {
                await client.DownloadAsync(release, output, progress, token);
                await output.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            installing();
            await Task.Run(() => Install(path, staged, id, release, StartAndWait));
        }
        finally
        {
            TryDelete(staged);
        }
    }

    internal static Version FileVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }

    internal static void Install(string path, string staged, Guid id, Release release,
        Action<string, Guid> start)
    {
        using (var image = File.OpenRead(staged))
        using (var pe = new PEReader(image))
        {
            if (pe.PEHeaders.CoffHeader.Machine != Machine.Amd64 || pe.PEHeaders.IsDll ||
                pe.PEHeaders.PEHeader?.Subsystem != Subsystem.WindowsGui || FileVersion(staged) != release.Version)
                throw new UpdateException("下载程序的版本或平台与发布记录不符。");
        }

        var backup = Backup(path, id);
        try
        {
            File.Replace(staged, path, backup);
        }
        catch (IOException)
        {
            // ReplaceFile may have renamed the original before reporting failure.
            if (!File.Exists(path) && File.Exists(backup)) File.Move(backup, path);
            throw;
        }

        try
        {
            // Lock the final file through startup and verify the actual bytes on disk.
            using var final = File.OpenRead(path);
            if (final.Length != release.Size ||
                !CryptographicOperations.FixedTimeEquals(SHA256.HashData(final), release.Sha256))
                throw new UpdateException("安装文件校验失败。");
            start(path, id);
        }
        catch (Exception)
        {
            try { File.Replace(backup, path, null); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new UpdateException($"自动恢复失败。请退出程序，将同目录的 {Path.GetFileName(backup)} 改回原程序名。");
            }
            throw new UpdateException("新版未能正常启动，已恢复原版本。");
        }
    }

    private static string Backup(string path, Guid id) => path + $".{id:N}.bak";
    private static string EventName(Guid id) => $@"Local\ChromeSwitch-Ready-{id:N}";

    private static void StartAndWait(string path, Guid id)
    {
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(id));
        var info = new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            UseShellExecute = false
        };
        info.Environment[RestartKey] = id.ToString("N");
        using var child = Process.Start(info) ?? throw new IOException();
        var timer = Stopwatch.StartNew();
        while (!ready.WaitOne(100))
        {
            if (child.HasExited) throw new IOException();
            if (timer.Elapsed < TimeSpan.FromSeconds(45)) continue;
            child.Kill();
            child.WaitForExit(5000);
            throw new TimeoutException();
        }
    }

    // Called only after the new management window has loaded. No command-line
    // update mode, arbitrary path, persistent updater or startup network check.
    internal static bool ConfirmRestart()
    {
        var value = Environment.GetEnvironmentVariable(RestartKey);
        if (!Guid.TryParseExact(value, "N", out var id) ||
            !EventWaitHandle.TryOpenExisting(EventName(id), out var ready)) return false;
        Environment.SetEnvironmentVariable(RestartKey, null);
        using (ready) ready.Set();
        _ = RemoveBackupAsync(Backup(Environment.ProcessPath!, id));
        return true;
    }

    private static async Task RemoveBackupAsync(string path)
    {
        // The old image can remain locked briefly while its window is closing.
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(300).ConfigureAwait(false);
            if (TryDelete(path)) return;
        }
    }

    private static bool TryDelete(string path)
    {
        try { File.Delete(path); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

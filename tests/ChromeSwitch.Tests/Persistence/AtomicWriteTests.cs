using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChromeSwitch.Core.Persistence;
using Xunit;

namespace ChromeSwitch.Tests.Persistence;

public sealed class AtomicWriteTests
{
    [Fact]
    public async Task 新建和替换都关闭临时流并写无BOM的UTF8()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var store = new AtomicJsonFileStore(path);

        var first = store.Write(
            new JsonObject { ["schemaVersion"] = 1, ["rules"] = new JsonArray() },
            () => VerifySchema(path));
        Assert.True(first.IsSuccess, first.Error?.UserMessage);
        Assert.Equal(new byte[] { 0x7b }, (await ReadFirstByte(path)));

        var second = store.Write(
            new JsonObject
            {
                ["schemaVersion"] = 1,
                ["rules"] = new JsonArray(),
                ["中文"] = "保留",
            },
            () => VerifySchema(path));

        Assert.True(second.IsSuccess, second.Error?.UserMessage);
        using (var json = JsonDocument.Parse(File.ReadAllBytes(path)))
        {
            Assert.Equal("保留", json.RootElement.GetProperty("中文").GetString());
        }

        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.bak"));
    }

    [Fact]
    public void 替换前失败保持原字节且清理临时文件()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var original = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"old\":true}");
        File.WriteAllBytes(path, original);
        var fileSystem = new FaultInjectingFileSystem { FailReplace = true };
        var store = new AtomicJsonFileStore(path, fileSystem);

        var result = store.Write(
            new JsonObject { ["schemaVersion"] = 1, ["old"] = false },
            () => null);

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_WRITE", result.Error!.Code);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    [Fact]
    public void Flush失败保持原文件不变()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var original = Encoding.UTF8.GetBytes("{\"schemaVersion\":1}");
        File.WriteAllBytes(path, original);
        var store = new AtomicJsonFileStore(
            path,
            new FaultInjectingFileSystem { FailFlush = true });

        var result = store.Write(new JsonObject { ["schemaVersion"] = 1 }, () => null);

        Assert.False(result.IsSuccess);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    [Fact]
    public void 替换后校验失败用备份恢复原字节()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var original = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"original\":true}");
        File.WriteAllBytes(path, original);
        var store = new AtomicJsonFileStore(path);

        var result = store.Write(
            new JsonObject { ["schemaVersion"] = 1, ["original"] = false },
            () => new ChromeSwitch.Core.Models.UserError("TEST_VERIFY", "合成校验失败"));

        Assert.False(result.IsSuccess);
        Assert.Equal("TEST_VERIFY", result.Error!.Code);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.bak"));
    }

    [Fact]
    public void 新建后校验失败恢复文件不存在状态()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var store = new AtomicJsonFileStore(path);

        var result = store.Write(
            new JsonObject { ["schemaVersion"] = 1 },
            () => new ChromeSwitch.Core.Models.UserError("TEST_VERIFY", "合成校验失败"));

        Assert.False(result.IsSuccess);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void 备份恢复失败保留新文件和备份现场()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        File.WriteAllText(path, "{\"schemaVersion\":1,\"old\":true}");
        var store = new AtomicJsonFileStore(
            path,
            new FaultInjectingFileSystem { FailRestore = true });

        var result = store.Write(
            new JsonObject { ["schemaVersion"] = 1, ["old"] = false },
            () => new ChromeSwitch.Core.Models.UserError("TEST_VERIFY", "合成校验失败"));

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_RESTORE_FAILED", result.Error!.Code);
        Assert.Contains("\"old\": false", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(directory.Path, "*.bak"));
    }

    [Fact]
    public void 只清理本程序命名且超过一天的残留()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var old = directory.FilePath(".config.json.123.0123456789abcdef0123456789abcdef.tmp");
        var fresh = directory.FilePath(".config.json.123.1123456789abcdef0123456789abcdef.tmp");
        var foreign = directory.FilePath(".config.json.foreign.tmp");
        File.WriteAllText(old, "old");
        File.WriteAllText(fresh, "fresh");
        File.WriteAllText(foreign, "foreign");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(foreign, DateTime.UtcNow.AddDays(-2));
        var store = new AtomicJsonFileStore(path);

        var result = store.Write(
            new JsonObject { ["schemaVersion"] = 1 },
            () => VerifySchema(path));

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public void 临时文件创建失败保持新建目标不存在()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var store = new AtomicJsonFileStore(
            path,
            new FaultInjectingFileSystem { FailCreate = true });

        var result = store.Write(new JsonObject { ["schemaVersion"] = 1 }, () => null);

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_WRITE", result.Error!.Code);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    [Fact]
    public void 新建Move失败保持目标不存在且不使用覆盖回退()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var store = new AtomicJsonFileStore(
            path,
            new FaultInjectingFileSystem { FailNewMove = true });

        var result = store.Write(new JsonObject { ["schemaVersion"] = 1 }, () => null);

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_WRITE", result.Error!.Code);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    [Fact]
    public void 锁路径按Windows不区分大小写生成小写哈希()
    {
        var path = Path.Combine(Path.GetTempPath(), "ChromeSwitch.Lock", "config.json");
        var lower = new CrossProcessFileLock(path.ToLowerInvariant());
        var upper = new CrossProcessFileLock(path.ToUpperInvariant());

        Assert.Equal(lower.MutexName, upper.MutexName);
        Assert.Matches("^Local\\\\ChromeSwitch\\.Json\\.[0-9a-f]{64}$", lower.MutexName);
    }

    [Fact]
    public void 遗弃Mutex按已获锁处理并可正常释放重用()
    {
        using var directory = new TestTempDirectory();
        var fileLock = new CrossProcessFileLock(directory.FilePath("rules.json"));
        using var keeper = new Mutex(false, fileLock.MutexName);
        var abandoned = new Thread(() =>
        {
            using var mutex = new Mutex(false, fileLock.MutexName);
            mutex.WaitOne();
        });
        abandoned.Start();
        abandoned.Join();

        var result = fileLock.Run(() =>
            ChromeSwitch.Core.Models.OperationResult<string>.Success("已重读"));
        var second = fileLock.Run(() =>
            ChromeSwitch.Core.Models.OperationResult<string>.Success("再次成功"));

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.True(second.IsSuccess, second.Error?.UserMessage);
    }

    [Fact]
    public void 锁等待超过五秒返回超时且不执行动作()
    {
        using var directory = new TestTempDirectory();
        var fileLock = new CrossProcessFileLock(directory.FilePath("config.json"));
        using var ready = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var mutex = new Mutex(false, fileLock.MutexName);
        var thread = new Thread(() =>
        {
            mutex.WaitOne();
            ready.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            mutex.ReleaseMutex();
        });
        thread.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(2)));
        var executed = false;

        var result = fileLock.Run(() =>
        {
            executed = true;
            return ChromeSwitch.Core.Models.OperationResult<bool>.Success(true);
        });
        release.Set();
        Assert.True(thread.Join(TimeSpan.FromSeconds(2)));

        Assert.False(result.IsSuccess);
        Assert.Equal("LOCK_TIMEOUT", result.Error!.Code);
        Assert.False(executed);
    }

    private static ChromeSwitch.Core.Models.UserError? VerifySchema(string path)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(path));
        return json.RootElement.GetProperty("schemaVersion").GetInt32() == 1
            ? null
            : new ChromeSwitch.Core.Models.UserError("TEST_SCHEMA", "版本不符");
    }

    private static async Task<byte[]> ReadFirstByte(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.NotEmpty(bytes);
        return [bytes[0]];
    }

    private sealed class FaultInjectingFileSystem : IAtomicFileSystem
    {
        private readonly PhysicalAtomicFileSystem _inner = new();

        public bool FailReplace { get; init; }

        public bool FailFlush { get; init; }

        public bool FailRestore { get; init; }

        public bool FailCreate { get; init; }

        public bool FailNewMove { get; init; }

        public bool FileExists(string path) => _inner.FileExists(path);

        public Stream CreateNew(string path)
        {
            if (FailCreate)
            {
                throw new IOException("合成临时文件创建失败");
            }

            return _inner.CreateNew(path);
        }

        public void FlushToDisk(Stream stream)
        {
            if (FailFlush)
            {
                throw new IOException("合成 Flush 失败");
            }

            _inner.FlushToDisk(stream);
        }

        public void Replace(string source, string target, string backup)
        {
            if (FailReplace)
            {
                throw new IOException("合成 Replace 失败");
            }

            _inner.Replace(source, target, backup);
        }

        public void Move(string source, string target, bool overwrite)
        {
            if (FailNewMove && !overwrite)
            {
                throw new IOException("合成新建 Move 失败");
            }

            if (FailRestore && overwrite && source.EndsWith(".bak", StringComparison.Ordinal))
            {
                throw new IOException("合成恢复失败");
            }

            _inner.Move(source, target, overwrite);
        }

        public void DeleteFile(string path) => _inner.DeleteFile(path);

        public string[] GetFiles(string directory, string pattern)
        {
            return _inner.GetFiles(directory, pattern);
        }

        public DateTimeOffset GetLastWriteTimeUtc(string path)
        {
            return _inner.GetLastWriteTimeUtc(path);
        }
    }
}

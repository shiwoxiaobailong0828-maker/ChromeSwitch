using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Persistence;

public sealed class AtomicWriteCompletionTests
{
    [Fact]
    public void 临时流写入中途失败保持原字节并清理现场()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var original = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"old\":true}");
        File.WriteAllBytes(path, original);
        var store = new AtomicJsonFileStore(path, new CompletionFaultFileSystem { FailWrite = true });

        var result = store.Write(new JsonObject { ["schemaVersion"] = 1 }, () => null);

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_WRITE", result.Error!.Code);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.bak"));
    }

    [Fact]
    public void Replace已生效后抛错仍从备份恢复原文件()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var original = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"old\":true}");
        File.WriteAllBytes(path, original);
        var store = new AtomicJsonFileStore(
            path,
            new CompletionFaultFileSystem { ApplyThenThrowReplace = true });

        var result = store.Write(new JsonObject { ["schemaVersion"] = 1, ["old"] = false }, () => null);

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_VERIFY", result.Error!.Code);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.bak"));
    }

    [Fact]
    public void 新建Move已生效后抛错仍恢复不存在状态()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var store = new AtomicJsonFileStore(
            path,
            new CompletionFaultFileSystem { ApplyThenThrowNewMove = true });

        var result = store.Write(new JsonObject { ["schemaVersion"] = 1 }, () => null);

        Assert.False(result.IsSuccess);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    [Fact]
    public void 校验回调抛IO异常也走备份恢复()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var original = Encoding.UTF8.GetBytes("{\"schemaVersion\":1}");
        File.WriteAllBytes(path, original);
        var store = new AtomicJsonFileStore(path);

        var result = store.Write(
            new JsonObject { ["schemaVersion"] = 1 },
            () => throw new IOException("合成替换后读取失败"));

        Assert.False(result.IsSuccess);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.bak"));
    }

    [Fact]
    public void 新文件恢复删除失败不会虚假声称存在备份()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var store = new AtomicJsonFileStore(
            path,
            new CompletionFaultFileSystem { FailNewTargetDelete = true });

        var result = store.Write(
            new JsonObject { ["schemaVersion"] = 1 },
            () => new UserError("TEST_VERIFY", "合成校验失败"));

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_RESTORE_FAILED", result.Error!.Code);
        Assert.DoesNotContain("备份", result.Error.UserMessage);
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.bak"));
    }

    [Fact]
    public void 陈旧备份和临时文件均只按自有命名清理()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var oldBackup = directory.FilePath(".config.json.123.2123456789abcdef0123456789abcdef.bak");
        var freshBackup = directory.FilePath(".config.json.123.3123456789abcdef0123456789abcdef.bak");
        var foreignBackup = directory.FilePath(".config.json.foreign.bak");
        File.WriteAllText(oldBackup, "旧");
        File.WriteAllText(freshBackup, "新");
        File.WriteAllText(foreignBackup, "外部");
        File.SetLastWriteTimeUtc(oldBackup, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(foreignBackup, DateTime.UtcNow.AddDays(-2));
        var store = new AtomicJsonFileStore(path);

        var result = store.Write(new JsonObject { ["schemaVersion"] = 1 }, () => null);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.False(File.Exists(oldBackup));
        Assert.True(File.Exists(freshBackup));
        Assert.True(File.Exists(foreignBackup));
    }

    [Fact]
    public async Task 仓储写入失败后同一命名锁仍可获取并释放()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var repository = new JsonRuleRepository(
            path,
            new HostNameNormalizer(),
            new CompletionFaultFileSystem { FailFlush = true });

        var failed = await repository.UpsertAsync(
            "example.com",
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            CancellationToken.None);
        Assert.False(failed.IsSuccess);
        var fileLock = new CrossProcessFileLock(path);
        var first = fileLock.Run(() => OperationResult<bool>.Success(true));
        var second = fileLock.Run(() => OperationResult<bool>.Success(true));

        Assert.True(first.IsSuccess, first.Error?.UserMessage);
        Assert.True(second.IsSuccess, second.Error?.UserMessage);
    }

    private sealed class CompletionFaultFileSystem : IAtomicFileSystem
    {
        private readonly PhysicalAtomicFileSystem _inner = new();

        public bool FailWrite { get; init; }
        public bool FailFlush { get; init; }
        public bool ApplyThenThrowReplace { get; init; }
        public bool ApplyThenThrowNewMove { get; init; }
        public bool FailNewTargetDelete { get; init; }

        public bool FileExists(string path) => _inner.FileExists(path);

        public Stream CreateNew(string path)
        {
            var stream = _inner.CreateNew(path);
            return FailWrite ? new WriteFailureStream(stream) : stream;
        }

        public void FlushToDisk(Stream stream)
        {
            if (FailFlush)
            {
                throw new IOException("合成落盘失败");
            }

            _inner.FlushToDisk(stream);
        }

        public void Replace(string source, string target, string backup)
        {
            _inner.Replace(source, target, backup);
            if (ApplyThenThrowReplace)
            {
                throw new IOException("合成 Replace 已生效后报错");
            }
        }

        public void Move(string source, string target, bool overwrite)
        {
            _inner.Move(source, target, overwrite);
            if (ApplyThenThrowNewMove && !overwrite)
            {
                throw new IOException("合成 Move 已生效后报错");
            }
        }

        public void DeleteFile(string path)
        {
            if (FailNewTargetDelete && path.EndsWith("rules.json", StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("合成新文件恢复删除失败");
            }

            _inner.DeleteFile(path);
        }

        public string[] GetFiles(string directory, string pattern) => _inner.GetFiles(directory, pattern);

        public DateTimeOffset GetLastWriteTimeUtc(string path) => _inner.GetLastWriteTimeUtc(path);
    }

    private sealed class WriteFailureStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, Math.Min(3, count));
            throw new IOException("合成临时流写入中途失败");
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer[..Math.Min(3, buffer.Length)]);
            throw new IOException("合成临时流写入中途失败");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

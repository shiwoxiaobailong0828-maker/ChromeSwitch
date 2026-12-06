using ChromeSwitch.SystemLayer.Icons;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class NativeIconExtractorTests
{
    [Fact]
    public void 大图标句柄移交调用方且未选句柄立即释放()
    {
        var files = new FakeLocalFileSystem();
        files.AddFile(@"C:\Browser\browser.exe");
        var native = new FakeNativeIconMethods();
        var extractor = new NativeIconExtractor(files, native);

        var result = extractor.Extract(@"C:\Browser\browser.exe", 32);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(new IntPtr(101), result.Value!.Value);
        Assert.Equal([new IntPtr(202)], native.Destroyed);
        result.Value.Dispose();
        result.Value.Dispose();
        Assert.Equal([new IntPtr(202), new IntPtr(101)], native.Destroyed);
    }

    [Fact]
    public void 小图标优先且大图标及时释放()
    {
        var files = new FakeLocalFileSystem();
        files.AddFile(@"C:\Browser\browser.exe");
        var native = new FakeNativeIconMethods();
        var extractor = new NativeIconExtractor(files, native);

        using var handle = extractor.Extract(@"C:\Browser\browser.exe", 16).Value!;

        Assert.Equal(new IntPtr(202), handle.Value);
        Assert.Equal([new IntPtr(101)], native.Destroyed);
    }

    [Fact]
    public void 提取失败释放全部已返回句柄()
    {
        var files = new FakeLocalFileSystem();
        files.AddFile(@"C:\Browser\browser.exe");
        var native = new FakeNativeIconMethods { Count = 0 };
        var extractor = new NativeIconExtractor(files, native);

        var result = extractor.Extract(@"C:\Browser\browser.exe", 32);

        Assert.False(result.IsSuccess);
        Assert.Equal(2, native.Destroyed.Count);
        Assert.Contains(new IntPtr(101), native.Destroyed);
        Assert.Contains(new IntPtr(202), native.Destroyed);
    }

    [Fact]
    public void 非法路径不会调用原生图标API()
    {
        var files = new FakeLocalFileSystem();
        var native = new FakeNativeIconMethods();
        var extractor = new NativeIconExtractor(files, native);

        var result = extractor.Extract(@"\\server\share\browser.exe", 32);

        Assert.False(result.IsSuccess);
        Assert.Equal(0, native.Calls);
    }
}

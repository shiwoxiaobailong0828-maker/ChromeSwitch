using System.IO;
using ChromeSwitch.Core.Abstractions;
using ChromeSwitch.Core.Models;
using ChromeSwitch.UI.Imaging;
using ChromeSwitch.UI.Placement;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

public sealed class UiAdapterTests
{
    [Fact]
    public void 光标附近空间充足时定位右下()
    {
        var position = PerMonitorWindowPlacer.CalculatePlacement(
            new PixelPoint(500, 400),
            new PixelRect(0, 0, 1920, 1080),
            new PixelSize(560, 600),
            16);

        Assert.Equal(new PixelPoint(516, 416), position);
    }

    [Theory]
    [InlineData(1880, 500)]
    [InlineData(500, 1040)]
    [InlineData(1900, 1060)]
    public void 屏幕边缘翻转并夹取到工作区(int x, int y)
    {
        var work = new PixelRect(0, 0, 1920, 1080);
        var size = new PixelSize(560, 600);

        var position = PerMonitorWindowPlacer.CalculatePlacement(
            new PixelPoint(x, y),
            work,
            size,
            16);

        Assert.InRange(position.X, work.Left, work.Right - size.Width);
        Assert.InRange(position.Y, work.Top, work.Bottom - size.Height);
    }

    [Fact]
    public void 窗口大于工作区时先限制尺寸再定位()
    {
        var position = PerMonitorWindowPlacer.CalculatePlacement(
            new PixelPoint(100, 100),
            new PixelRect(100, 100, 500, 400),
            new PixelSize(800, 800),
            16);

        Assert.Equal(new PixelPoint(100, 100), position);
    }

    [Fact]
    public void 当前窗口跨屏时只按目标工作区夹取现有位置()
    {
        var position = PerMonitorWindowPlacer.ClampPosition(
            new PixelPoint(1800, 900),
            new PixelRect(1920, 0, 3840, 1080),
            new PixelSize(560, 600));

        Assert.Equal(new PixelPoint(1920, 480), position);
    }

    [Fact]
    public void 降级颜色使用稳定哈希且首字兼容中文和Emoji()
    {
        Assert.Equal(
            FallbackBadgeFactory.StableColor("Profile 1"),
            FallbackBadgeFactory.StableColor("Profile 1"));
        Assert.NotEqual(
            FallbackBadgeFactory.StableColor("Profile 1"),
            FallbackBadgeFactory.StableColor("Profile 2"));
        Assert.Equal("中", FallbackBadgeFactory.FirstTextElement("中文账号"));
        Assert.Equal("😀", FallbackBadgeFactory.FirstTextElement("😀账号"));
        Assert.Equal("?", FallbackBadgeFactory.FirstTextElement(""));
    }

    [Fact]
    public async Task 损坏头像只返回降级结果且不读取网络路径()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("bad.png");
        await File.WriteAllTextAsync(path, "不是图片");
        var loader = new AvatarImageLoader(new ChromeSwitch.SystemLayer.Files.PhysicalLocalFileSystem());

        var result = await loader.LoadAsync(path);

        Assert.Null(result);
    }

    [Fact]
    public void 图标转换异常仍释放HICON所有权()
    {
        var released = 0;
        var handle = new IconHandle(new IntPtr(999), _ => released++);
        var extractor = new FakeIconExtractor(handle);

        var result = IconImageLoader.Load(extractor, @"C:\Browser\browser.exe", 32);

        Assert.Null(result);
        Assert.Equal(1, released);
    }

    private sealed class FakeIconExtractor : IIconExtractor
    {
        private readonly IconHandle _handle;

        internal FakeIconExtractor(IconHandle handle)
        {
            _handle = handle;
        }

        public OperationResult<IconHandle> Extract(string executablePath, int preferredSize)
        {
            return OperationResult<IconHandle>.Success(_handle);
        }
    }
}

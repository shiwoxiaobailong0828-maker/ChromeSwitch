using System.Runtime.InteropServices;
using ChromeSwitch.UI.Services;
using Xunit;

namespace ChromeSwitch.Tests.Ui;

public sealed class ClipboardServiceTests
{
    [Fact]
    public void 剪贴板占用时最多重试并最终使用持久复制()
    {
        var backend = new FakeClipboardBackend { Failures = 2 };
        var service = new ClipboardService(backend);

        var result = service.Copy("https://example.com/a%22b");

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Equal(3, backend.Calls.Count);
        Assert.All(backend.Calls, call => Assert.True(call.Persist));
        Assert.All(backend.Calls, call => Assert.Equal("https://example.com/a%22b", call.Text));
    }

    [Fact]
    public void 三次失败后返回中文错误且不再重试()
    {
        var backend = new FakeClipboardBackend { Failures = 3 };
        var service = new ClipboardService(backend);

        var result = service.Copy("https://example.com/");

        Assert.False(result.IsSuccess);
        Assert.Equal("CLIPBOARD_FAILED", result.Error!.Code);
        Assert.Equal(3, backend.Calls.Count);
    }

    private sealed class FakeClipboardBackend : IClipboardBackend
    {
        public int Failures { get; init; }

        public List<(string Text, bool Persist)> Calls { get; } = [];

        public void SetDataObject(string text, bool persist)
        {
            Calls.Add((text, persist));
            if (Calls.Count <= Failures)
            {
                throw new ExternalException("合成剪贴板占用");
            }
        }
    }
}

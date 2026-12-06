using System.Windows;
using ChromeSwitch.Core.Models;

namespace ChromeSwitch.UI.Services;

internal interface IClipboardBackend
{
    void SetDataObject(string text, bool persist);
}

internal sealed class WpfClipboardBackend : IClipboardBackend
{
    public void SetDataObject(string text, bool persist)
    {
        Clipboard.SetDataObject(text, persist);
    }
}

internal sealed class ClipboardService : IClipboardService
{
    private readonly IClipboardBackend _backend;

    internal ClipboardService()
        : this(new WpfClipboardBackend())
    {
    }

    internal ClipboardService(IClipboardBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public OperationResult<bool> Copy(string originalText)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                _backend.SetDataObject(originalText, persist: true);
                return OperationResult<bool>.Success(true);
            }
            catch (Exception exception) when (
                exception is System.Runtime.InteropServices.ExternalException or
                InvalidOperationException or
                ArgumentException)
            {
                if (attempt < 2)
                {
                    Thread.Sleep(50);
                }
            }
        }

        return OperationResult<bool>.Failure(new UserError(
            "CLIPBOARD_FAILED",
            "剪贴板当前不可用，链接尚未复制，请重试。"));
    }
}

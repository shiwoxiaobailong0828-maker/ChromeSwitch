using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChromeSwitch.UI.Styles;

/// <summary>
/// 生成一次性的极细单色磨砂噪点平铺画刷（零外部资源文件、零运行时开销）。
/// 配合低 alpha 亚克力与极淡冷暖高光渐变，让纯白/纯灰背景上也有真实磨砂玻璃的微颗粒质感。
/// </summary>
internal static class FrostedNoise
{
    private const int TileSize = 128;
    private static readonly Lazy<ImageBrush> CachedBrush = new(CreateBrush);

    internal static ImageBrush Brush => CachedBrush.Value;

    private static ImageBrush CreateBrush()
    {
        var pixels = new byte[TileSize * TileSize * 4];
        uint state = 0x9E3779B9u;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            // Xorshift32 确定性微颗粒，避免每次启动噪点闪烁差异。
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;

            var bright = (state & 1) == 0;
            var alpha = (byte)((state >> 8) & 0xFF);
            // 只在约 65% 像素上撒极淡黑/白微粒，保持颗粒细腻不脏。
            if (alpha > 165)
            {
                pixels[i] = 0;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
                pixels[i + 3] = 0;
            }
            else
            {
                var c = bright ? (byte)255 : (byte)0;
                pixels[i] = c;
                pixels[i + 1] = c;
                pixels[i + 2] = c;
                pixels[i + 3] = (byte)(alpha * 22 / 165);
            }
        }

        var bitmap = BitmapSource.Create(
            TileSize,
            TileSize,
            96,
            96,
            PixelFormats.Bgra32,
            palette: null,
            pixels,
            TileSize * 4);
        bitmap.Freeze();

        var brush = new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, TileSize, TileSize),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
        };
        brush.Freeze();
        return brush;
    }
}

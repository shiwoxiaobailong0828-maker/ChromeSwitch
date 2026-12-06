using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChromeSwitch.UI.Imaging;

internal static class FallbackBadgeFactory
{
    private static readonly Color[] Palette =
    [
        Color.FromRgb(219, 234, 254),
        Color.FromRgb(220, 252, 231),
        Color.FromRgb(254, 226, 226),
        Color.FromRgb(243, 232, 255),
        Color.FromRgb(255, 237, 213),
        Color.FromRgb(204, 251, 241),
    ];

    internal static Color StableColor(string stableId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(stableId));
        return Palette[hash[0] % Palette.Length];
    }

    internal static string FirstTextElement(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "?";
        }

        var first = StringInfo.GetNextTextElement(text);
        return string.IsNullOrEmpty(first) ? "?" : first;
    }

    internal static ImageSource Create(string stableId, string displayName, int size = 64)
    {
        var background = new SolidColorBrush(StableColor(stableId));
        background.Freeze();
        var foreground = new SolidColorBrush(Color.FromRgb(31, 41, 55));
        foreground.Freeze();
        var text = new FormattedText(
            FirstTextElement(displayName),
            CultureInfo.GetCultureInfo("zh-CN"),
            FlowDirection.LeftToRight,
            new Typeface(
                new FontFamily("Microsoft YaHei UI"),
                FontStyles.Normal,
                FontWeights.SemiBold,
                FontStretches.Normal),
            size * 0.40,
            foreground,
            96);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawEllipse(background, null, new Point(size / 2.0, size / 2.0), size / 2.0, size / 2.0);
            context.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}

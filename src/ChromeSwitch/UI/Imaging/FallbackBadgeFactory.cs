using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChromeSwitch.UI.Imaging;

internal static class FallbackBadgeFactory
{
    private static readonly Color[] LightPalette =
    [
        Color.FromRgb(219, 234, 254),
        Color.FromRgb(220, 252, 231),
        Color.FromRgb(254, 226, 226),
        Color.FromRgb(243, 232, 255),
        Color.FromRgb(255, 237, 213),
        Color.FromRgb(204, 251, 241),
    ];

    private static readonly Color[] DarkPalette =
    [
        Color.FromRgb(37, 99, 235),
        Color.FromRgb(5, 150, 105),
        Color.FromRgb(124, 58, 237),
        Color.FromRgb(217, 119, 6),
        Color.FromRgb(219, 39, 119),
        Color.FromRgb(8, 145, 178),
    ];

    internal static Color StableColor(string stableId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(stableId));
        return LightPalette[hash[0] % LightPalette.Length];
    }

    internal static Color StableColor(string stableId, bool isDarkTheme)
    {
        if (!isDarkTheme)
        {
            return StableColor(stableId);
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(stableId));
        return DarkPalette[hash[0] % DarkPalette.Length];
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

    internal static ImageSource Create(
        string stableId,
        string displayName,
        int size = 64,
        double dpiScale = 1.0,
        uint? preferredArgb = null,
        bool isDarkTheme = false)
    {
        var effectiveScale = double.IsFinite(dpiScale) && dpiScale > 0 ? Math.Min(dpiScale, 4.0) : 1.0;
        var pixelSize = Math.Max(16, (int)Math.Ceiling(size * effectiveScale));
        Color bgColor;
        if (preferredArgb.HasValue)
        {
            var argb = preferredArgb.Value;
            bgColor = Color.FromRgb(
                (byte)((argb >> 16) & 0xFF),
                (byte)((argb >> 8) & 0xFF),
                (byte)(argb & 0xFF));
        }
        else
        {
            bgColor = StableColor(stableId, isDarkTheme);
        }

        var luminance = (0.299 * bgColor.R + 0.587 * bgColor.G + 0.114 * bgColor.B) / 255.0;
        var fgColor = luminance > 0.62
            ? Color.FromRgb(15, 23, 42)
            : Color.FromRgb(255, 255, 255);

        var baseColor = bgColor;
        var lightColor = Color.FromRgb(
            (byte)Math.Min(255, baseColor.R + (255 - baseColor.R) * 0.28),
            (byte)Math.Min(255, baseColor.G + (255 - baseColor.G) * 0.28),
            (byte)Math.Min(255, baseColor.B + (255 - baseColor.B) * 0.28));
        var deepColor = Color.FromRgb(
            (byte)Math.Max(0, baseColor.R * 0.88),
            (byte)Math.Max(0, baseColor.G * 0.88),
            (byte)Math.Max(0, baseColor.B * 0.88));
        var background = new LinearGradientBrush(lightColor, deepColor, new Point(0.15, 0.08), new Point(0.88, 0.92));
        background.Freeze();
        var sheen = new RadialGradientBrush
        {
            Center = new Point(0.32, 0.22),
            GradientOrigin = new Point(0.32, 0.22),
            RadiusX = 0.65,
            RadiusY = 0.65,
            GradientStops =
            [
                new GradientStop(Color.FromArgb(64, 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0),
            ],
        };
        sheen.Freeze();
        var foreground = new SolidColorBrush(fgColor);
        foreground.Freeze();
        var dpi = 96.0 * effectiveScale;
        var text = new FormattedText(
            FirstTextElement(displayName),
            CultureInfo.GetCultureInfo("zh-CN"),
            FlowDirection.LeftToRight,
            new Typeface(
                new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI"),
                FontStyles.Normal,
                FontWeights.SemiBold,
                FontStretches.Normal),
            size * 0.46,
            foreground,
            effectiveScale);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var center = new Point(size / 2.0, size / 2.0);
            var radius = size / 2.0;
            context.DrawEllipse(background, null, center, radius, radius);
            context.DrawEllipse(sheen, null, center, radius, radius);
            context.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
        }

        var bitmap = new RenderTargetBitmap(pixelSize, pixelSize, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace ChromeSwitch.UI.Styles;

internal enum AppThemeMode
{
    System,
    Light,
    Dark,
}

internal static class ThemeManager
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    private static readonly Uri LightThemeUri = new("/ChromeSwitch;component/UI/Styles/Theme.Light.xaml", UriKind.Relative);
    private static readonly Uri DarkThemeUri = new("/ChromeSwitch;component/UI/Styles/Theme.Dark.xaml", UriKind.Relative);

    internal static AppThemeMode CurrentMode { get; private set; } = AppThemeMode.Dark;

    internal static bool IsDarkTheme { get; private set; } = true;

    internal static void ApplyDefaultTheme() => Apply(AppThemeMode.Dark);

    internal static void ApplySystemTheme() => Apply(AppThemeMode.System);

    internal static void ApplyFromConfig(string? configTheme)
    {
        var mode = configTheme?.Trim().ToLowerInvariant() switch
        {
            "light" => AppThemeMode.Light,
            "system" => AppThemeMode.System,
            "dark" => AppThemeMode.Dark,
            _ => AppThemeMode.Dark,
        };
        Apply(mode);
    }

    internal static string ModeConfigValue => CurrentMode switch
    {
        AppThemeMode.Light => "light",
        AppThemeMode.System => "system",
        _ => "dark",
    };

    internal static AppThemeMode CycleTheme()
    {
        var next = CurrentMode switch
        {
            AppThemeMode.Dark => AppThemeMode.Light,
            AppThemeMode.Light => AppThemeMode.System,
            _ => AppThemeMode.Dark,
        };
        Apply(next);
        return next;
    }

    internal static string ModeDisplayText => CurrentMode switch
    {
        AppThemeMode.Light => "外观：浅色",
        AppThemeMode.Dark => "外观：深色",
        _ => IsDarkTheme ? "外观：跟随系统 (深色)" : "外观：跟随系统 (浅色)",
    };

    internal static void Apply(AppThemeMode mode)
    {
        CurrentMode = mode;
        var useDark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => DetectSystemDarkTheme(),
        };
        IsDarkTheme = useDark;

        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var dictionaries = app.Resources.MergedDictionaries;
        var targetUri = useDark ? DarkThemeUri : LightThemeUri;
        var replacement = new ResourceDictionary { Source = targetUri };
        foreach (var value in replacement.Values)
        {
            if (value is Freezable { CanFreeze: true, IsFrozen: false } freezable)
            {
                freezable.Freeze();
            }
        }
        var existingIndex = -1;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source?.OriginalString;
            if (source is not null &&
                (source.EndsWith("Theme.Light.xaml", StringComparison.OrdinalIgnoreCase) ||
                 source.EndsWith("Theme.Dark.xaml", StringComparison.OrdinalIgnoreCase)))
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex >= 0)
        {
            dictionaries[existingIndex] = replacement;
        }
        else
        {
            dictionaries.Insert(Math.Min(1, dictionaries.Count), replacement);
        }

        if (app.Dispatcher.CheckAccess())
        {
            foreach (Window window in app.Windows)
            {
                ApplyWindowChromeAttributes(window);
                // 亚克力 tint（Win10）/降级纯色跟随深浅；未 Apply 过的窗口内部直接忽略。
                Interop.AcrylicBackdrop.Refresh(window, useDark);
            }
        }
    }

    internal static void ApplyWindowChromeAttributes(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var dark = IsDarkTheme ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        var corner = DwmwcpRound;
        _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref corner, sizeof(int));
    }

    private static bool DetectSystemDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int lightValue)
            {
                return lightValue == 0;
            }
        }
        catch (Exception)
        {
            // Ignore restricted registry environments and fall back to Light theme.
        }

        return false;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);
}

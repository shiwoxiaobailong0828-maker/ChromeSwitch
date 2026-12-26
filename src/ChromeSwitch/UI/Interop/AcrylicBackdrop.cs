using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ChromeSwitch.UI.Interop;

/// <summary>
/// DWM 模糊位于窗口内容之后。优先使用低透明度着色的亚克力，失败时尝试
/// Win11 系统背景，最后使用主题实色底板。三种情况下都由 GlassSurface 叠加暖色。
/// 保留原生窗口阴影与缩放边框，不启用 AllowsTransparency。
/// </summary>
internal static class AcrylicBackdrop
{
    // DwmSetWindowAttribute 属性号
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;

    private const int DwmwcpRound = 2;          // 圆角（Win11）
    private const int DwmsbtTransientWindow = 3; // 亚克力 backdrop

    // SetWindowCompositionAttribute
    private const int WcaAccentPolicy = 19;
    private const int AccentEnableAcrylicBlurBehind = 4;

    // Native ABGR tint. Warm ivory (#FFF2E4) or charcoal (#201C1A).
    private const int AcrylicTintLightAbgr = unchecked((int)0x58E4F2FF);
    private const int AcrylicTintDarkAbgr = unchecked((int)0x801A1C20);

    private sealed class BackdropState
    {
        internal bool IsDarkTheme;
        internal bool Hooked;
    }

    // 只跟踪 Apply 过的窗口；ThemeManager 主题切换时 Refresh 只作用于这些窗口。
    private static readonly ConditionalWeakTable<Window, BackdropState> States = new();

    /// <summary>
    /// 在窗口构造后、显示前调用即可；内部等 SourceInitialized 拿到句柄再应用。
    /// </summary>
    /// <param name="window">目标窗口，其 Background 应为透明。</param>
    /// <param name="isDarkTheme">当前是否深色主题，决定 Win10 tint 与降级色。</param>
    internal static void Apply(Window window, bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(window);

        var state = States.GetOrCreateValue(window);
        state.IsDarkTheme = isDarkTheme;

        if (!state.Hooked)
        {
            state.Hooked = true;
            window.SourceInitialized += (_, _) => ApplyCore(window, state);
            // WindowChrome 在窗口加载时还会再写一遍 DWM 框架延伸，可能把
            // SourceInitialized 时设好的 backdrop 冲掉；Loaded 后补刷一次。
            window.Loaded += (_, _) => ApplyCore(window, state);
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            ApplyCore(window, state);
        }
    }

    /// <summary>
    /// 主题切换后调用：更新 Win10 tint / 降级纯色。未 Apply 过的窗口直接忽略；
    /// 窗口句柄还没建好时只记下新主题，等 SourceInitialized 时按新主题应用。
    /// </summary>
    internal static void Refresh(Window window, bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!States.TryGetValue(window, out var state))
        {
            return;
        }

        state.IsDarkTheme = isDarkTheme;
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            ApplyCore(window, state);
        }
    }

    private static void ApplyCore(Window window, BackdropState state)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            // HWND 尚未创建，等 SourceInitialized / Loaded 触发后再应用，不提前写入不透明降级底色。
            return;
        }

        var fallbackBrush = ResolveFallbackBrush(window, state.IsDarkTheme);

        // 让 WPF 合成面透明，DWM 的模糊才能透到客户区；
        // 不开 AllowsTransparency，原生阴影/缩放边框/标题栏全部保留。
        if (HwndSource.FromHwnd(handle) is { } source)
        {
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
        }

        // 主题切换后重跑本方法时，先把上次降级写入的本地 Background 换回
        // XAML 的 DynamicResource 透明背景，亚克力才能透出来。
        // （不能用 ClearValue：那会连 DynamicResource 表达式一起清掉。）
        window.SetResourceReference(Window.BackgroundProperty, "WindowBackgroundBrush");

        // 先把 immersive dark mode 与当前主题对齐再上 backdrop，
        // 否则系统材质会按旧的深/浅标记渲染（浅色界面配深灰底就是这么来的）。
        var immersiveDark = state.IsDarkTheme ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref immersiveDark, sizeof(int));

        // 注意：必须等窗口拿到 HWND（SourceInitialized/Loaded）后再调 DWM/WCA。
        // 若两者均失败才降级为不透明纯色，避免平时误把背景刷成实心灰。
        var applied = TryApplyAccentAcrylic(handle, state.IsDarkTheme) || TryApplySystemBackdrop(handle);

        // Win11 圆角，失败无所谓（Win10 会直接返回错误码）。
        var corner = DwmwcpRound;
        _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref corner, sizeof(int));

        if (!applied)
        {
            // 优雅降级：恢复不透明纯色，避免出现黑底/透明穿帮。
            if (HwndSource.FromHwnd(handle) is { } fallbackSource)
            {
                fallbackSource.CompositionTarget.BackgroundColor =
                    fallbackBrush is SolidColorBrush solid ? solid.Color : Colors.White;
            }

            window.Background = fallbackBrush;
        }
    }

    private static Brush ResolveFallbackBrush(Window window, bool isDarkTheme)
    {
        // 主题字典里有 WindowFallbackBrush 就用它（主题切换后取到的即新主题的值）；
        // 取不到时用与主题文件一致的硬编码兜底，避免降级路径再出意外。
        if (window.TryFindResource("WindowFallbackBrush") is SolidColorBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(isDarkTheme
            ? Color.FromRgb(0x21, 0x1E, 0x1C)
            : Color.FromRgb(0xFF, 0xF3, 0xE6));
    }

    private static bool TryApplySystemBackdrop(IntPtr handle)
    {
        // DWMWA_SYSTEMBACKDROP_TYPE 需要 Win11 22H2（build 22621）起。
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            return false;
        }

        var backdropType = DwmsbtTransientWindow;
        var hr = DwmSetWindowAttribute(handle, DwmwaSystemBackdropType, ref backdropType, sizeof(int));
        if (hr != 0)
        {
            return false;
        }

        // 把 DWM 框架延伸到整个客户区，backdrop 才会铺满窗口内容区。
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        return DwmExtendFrameIntoClientArea(handle, ref margins) == 0;
    }

    private static bool TryApplyAccentAcrylic(IntPtr handle, bool isDarkTheme)
    {
        var accent = new AccentPolicy
        {
            AccentState = AccentEnableAcrylicBlurBehind,
            AccentFlags = 2,
            GradientColor = isDarkTheme ? AcrylicTintDarkAbgr : AcrylicTintLightAbgr,
            AnimationId = 0,
        };

        var accentSize = Marshal.SizeOf<AccentPolicy>();
        var accentPtr = Marshal.AllocHGlobal(accentSize);
        try
        {
            Marshal.StructureToPtr(accent, accentPtr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = accentPtr,
                SizeOfData = accentSize,
            };
            return SetWindowCompositionAttribute(handle, ref data);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(accentPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowCompositionAttribute(
        IntPtr hwnd, ref WindowCompositionAttributeData data);
}

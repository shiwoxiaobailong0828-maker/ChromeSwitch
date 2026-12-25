using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ChromeSwitch.UI.Interop;

/// <summary>
/// 给窗口客户区加真毛玻璃（亚克力模糊）背景，保留原生标题栏/拖动/缩放/关闭按钮。
///
/// 路线（2026-12-25 实机修正）：
/// 1. 首选 SetWindowCompositionAttribute 的 ACCENT_ENABLE_ACRYLICBLURBEHIND，
///    tint 用低 alpha（浅约 45% / 深约 55%），壁纸颜色真透出来、是预览图那种
///    毛玻璃。原先首选的 Win11 系统 backdrop（DWMSBT_TRANSIENTWINDOW）材质
///    本身是高不透明的闷灰，实机整窗发灰、看不出透感，故降为次选。
/// 2. accent 亚克力失败时（极旧系统等）：Win11 22H2+ 系统 backdrop 兜底。
/// 3. 两条都失败：降级为主题的 WindowFallbackBrush 纯色，界面照常可用；
///    主题切换时降级色同步更新。
/// 注意：Windows「透明效果」开关关着时，亚克力会被系统渲染成实心色，
/// 需在 设置&gt;个性化&gt;颜色 里打开透明效果。
///
/// 关键点：不使用 AllowsTransparency（那会丢窗口阴影和缩放边框），
/// 而是把 HwndSource 的 CompositionTarget 背景设为透明，让 DWM 的模糊透出来；
/// XAML 里窗口 Background 需为透明（主题 WindowBackgroundBrush 已设为 Transparent）。
/// 无边框窗（如选号窗）需配合 WindowChrome GlassFrameThickness=-1 全玻璃框架，
/// 否则 WindowChrome 会把框架延伸重置掉、亚克力铺不满客户区。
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

    // 亚克力 tint，格式为 ABGR（0xAABBGGRR）。alpha 压到更低以放大壁纸/底窗透感，
    // 再叠窗口内极淡的冷暖高光渐变与微颗粒噪点（AmbientGlassBrush / FrostedNoise）：
    // 浅色：#F7F8FA，alpha 约 26%（0x42）；深色：#14161A，alpha 约 42%（0x6B）。
    private const int AcrylicTintLightAbgr = unchecked((int)0x42FAF8F7);
    private const int AcrylicTintDarkAbgr = unchecked((int)0x6B1A1614);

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
            ? Color.FromRgb(0x17, 0x18, 0x1C)
            : Color.FromRgb(0xF5, 0xF5, 0xF7));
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

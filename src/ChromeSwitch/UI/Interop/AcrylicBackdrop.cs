using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ChromeSwitch.UI.Interop;

/// <summary>
/// 给窗口客户区加真毛玻璃（亚克力模糊）背景，保留原生标题栏/拖动/缩放/关闭按钮。
///
/// 路线：
/// 1. Win11 22H2+（build &gt;= 22621）：DWM 系统 backdrop（DWMWA_SYSTEMBACKDROP_TYPE = 亚克力），
///    并把 DWM 框架延伸进客户区，性能最好、拖动不卡。backdrop 的明暗跟随
///    ThemeManager 设置的 immersive dark mode 属性。
/// 2. Win10 / 旧 Win11：SetWindowCompositionAttribute 的 ACCENT_ENABLE_ACRYLICBLURBEHIND，
///    tint 按深浅主题切换（浅：浅灰白；深：深灰黑）。
/// 3. 两条都失败（极旧系统/远程桌面等）：降级为主题的 WindowFallbackBrush 纯色，
///    界面照常可用；主题切换时降级色同步更新。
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
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;

    private const int DwmwcpRound = 2;          // 圆角（Win11）
    private const int DwmsbtTransientWindow = 3; // 亚克力 backdrop

    // SetWindowCompositionAttribute
    private const int WcaAccentPolicy = 19;
    private const int AccentEnableAcrylicBlurBehind = 4;

    // 亚克力 tint，格式为 ABGR（0xAABBGGRR）。
    // 浅色：#F2F5F5 浅灰白，alpha 约 60%；深色：#1B1D24 深灰黑，alpha 约 80% 保可读性。
    private const int AcrylicTintLightAbgr = unchecked((int)0x99F5F2F2);
    private const int AcrylicTintDarkAbgr = unchecked((int)0xCC241D1B);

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

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            ApplyCore(window, state);
            return;
        }

        if (!state.Hooked)
        {
            state.Hooked = true;
            window.SourceInitialized += (_, _) => ApplyCore(window, state);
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
        var fallbackBrush = ResolveFallbackBrush(window, state.IsDarkTheme);
        if (handle == IntPtr.Zero)
        {
            window.Background = fallbackBrush;
            return;
        }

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

        var applied = TryApplySystemBackdrop(handle) || TryApplyAccentAcrylic(handle, state.IsDarkTheme);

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
            AccentFlags = 2, // 绘制边框/阴影区域，避免边缘发灰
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

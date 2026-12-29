using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DesktopWidgets.Infrastructure;

/// <summary>
/// Manages independent ColorScheme ("dark" / "light") and BackgroundStyle
/// ("acrylic", "solid", "highcontrast", "transparent") plus 3 native DWM corner modes.
/// - Acrylic uses proven ACCENT_ENABLE_ACRYLICBLURBEHIND without NCRP/DWMSBT_NONE/SWP_FRAMECHANGED
///   so blur never drops to flat gray on Windows 11 26H2 (Build 26300).
/// - Subtle 1px WPF edge border separates cards cleanly on Standard, Small, and Sharp corners.
/// - Transparent uses AllowsTransparency=true (zero DWM glass, border, or blur).
/// </summary>
public static class AcrylicHelper
{
    // Cool-slate tint for Dark Acrylic (#141B29 -> BGR 0x00291B14)
    private const uint DarkTintBgr = 0x00291B14;
    // Soft frosty-white tint for Light Acrylic (#F4F6FA -> BGR 0x00FAF6F4)
    private const uint LightTintBgr = 0x00FAF6F4;

    public const int DefaultGlassOpacityPercent = 18;

    private static readonly SolidColorBrush HitTestableTransparent = Freeze(Color.FromArgb(0x01, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush DarkEdge = Freeze(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush LightEdge = Freeze(Color.FromArgb(0x26, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush DarkSolidFill = Freeze(Color.FromRgb(0x1C, 0x1E, 0x24));
    private static readonly SolidColorBrush LightSolidFill = Freeze(Color.FromRgb(0xF2, 0xF2, 0xF7));
    private static readonly SolidColorBrush OledBlackFill = Freeze(Color.FromRgb(0x00, 0x00, 0x00));
    private static readonly SolidColorBrush PureWhiteFill = Freeze(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush DarkHoverFill = Freeze(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush DarkHoverBorder = Freeze(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush LightHoverFill = Freeze(Color.FromArgb(0x0E, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush LightHoverBorder = Freeze(Color.FromArgb(0x48, 0x00, 0x00, 0x00));

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static string NormalizeScheme(string? scheme)
        => string.Equals(scheme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";

    public static string NormalizeStyle(string? style) => style?.ToLowerInvariant() switch
    {
        "solid" or "darkgray" => "solid",
        "highcontrast" or "oled" or "purewhite" => "highcontrast",
        "transparent" => "transparent",
        _ => "acrylic"
    };

    public static string DefaultClockColor(string? scheme)
        => NormalizeScheme(scheme) == "light" ? "#1C1C1E" : "#D2D7E0";

    public static uint BuildTintColor(string? scheme, int opacityPercent)
    {
        bool light = NormalizeScheme(scheme) == "light";
        int clamped = Math.Clamp(opacityPercent, 4, 75);
        // Light acrylic over dark wallpapers needs a slightly higher frosted-white floor to keep dark ink legible.
        int effective = light ? Math.Clamp(clamped + 34, 40, 88) : clamped;
        uint alpha = (uint)Math.Round(effective / 100.0 * 255.0);
        return (alpha << 24) | (light ? LightTintBgr : DarkTintBgr);
    }

    public static int ToDwmCornerPreference(string? cornerStyle) => cornerStyle?.ToLowerInvariant() switch
    {
        "small" => Win32Interop.DWMWCP_ROUNDSMALL,
        "sharp" => Win32Interop.DWMWCP_DONOTROUND,
        _ => Win32Interop.DWMWCP_ROUND
    };

    public static double ToInnerCornerRadius(string? cornerStyle) => cornerStyle?.ToLowerInvariant() switch
    {
        "small" => 4.0,
        "sharp" => 0.0,
        _ => 8.0
    };

    public static void ApplyWindowChromeTheme(Window window, string colorScheme, string backgroundStyle, int opacityPercent, string cornerStyle)
    {
        if (window.AllowsTransparency)
        {
            window.Background = Brushes.Transparent;
            return;
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        ApplyWindowChromeTheme(hwnd, colorScheme, backgroundStyle, opacityPercent, cornerStyle);
    }

    public static void ApplyWindowChromeTheme(IntPtr hwnd, string colorScheme, string backgroundStyle, int opacityPercent, string cornerStyle)
    {
        if (hwnd == IntPtr.Zero) return;

        string scheme = NormalizeScheme(colorScheme);
        string style = NormalizeStyle(backgroundStyle);
        bool light = scheme == "light";

        int darkMode = light ? 0 : 1;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        // Remove raw DWM frame border so our DPI-accurate 1px WPF edge border defines clean separation on all corner modes.
        int noBorder = Win32Interop.DWMWA_COLOR_NONE;
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_BORDER_COLOR, ref noBorder, sizeof(int));

        int cornerPref = ToDwmCornerPreference(cornerStyle);
        Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        if (style == "acrylic")
        {
            ApplyAccent(hwnd, new Win32Interop.AccentPolicy
            {
                AccentState = Win32Interop.AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
                AccentFlags = 0,
                GradientColor = BuildTintColor(scheme, opacityPercent),
                AnimationId = 0
            });
        }
        else
        {
            ApplyAccent(hwnd, new Win32Interop.AccentPolicy
            {
                AccentState = Win32Interop.AccentState.ACCENT_DISABLED,
                AccentFlags = 0,
                GradientColor = 0,
                AnimationId = 0
            });
        }
    }

    public static (Brush Background, Brush BorderBrush, Thickness BorderThickness) GetSurfaceBrushes(
        string colorScheme,
        string backgroundStyle,
        bool isHoverUnlocked = false)
    {
        bool light = NormalizeScheme(colorScheme) == "light";
        string style = NormalizeStyle(backgroundStyle);
        Brush edge = light ? LightEdge : DarkEdge;

        return style switch
        {
            "solid" => (light ? LightSolidFill : DarkSolidFill, edge, new Thickness(1)),
            "highcontrast" => (light ? PureWhiteFill : OledBlackFill, edge, new Thickness(1)),
            "transparent" => (
                isHoverUnlocked ? (light ? LightHoverFill : DarkHoverFill) : HitTestableTransparent,
                isHoverUnlocked ? (light ? LightHoverBorder : DarkHoverBorder) : Brushes.Transparent,
                new Thickness(isHoverUnlocked ? 1 : 0)
            ),
            // Acrylic keeps #01000000 (no double-tinting over DWM blur) + crisp 1px edge so Small/Sharp stay defined.
            _ => (HitTestableTransparent, edge, new Thickness(1))
        };
    }

    private static void ApplyAccent(IntPtr hwnd, Win32Interop.AccentPolicy accent)
    {
        int size = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new Win32Interop.WindowCompositionAttributeData
            {
                Attribute = Win32Interop.WindowCompositionAttribute.WCA_ACCENT_POLICY,
                SizeOfData = size,
                Data = ptr
            };
            Win32Interop.SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }
}

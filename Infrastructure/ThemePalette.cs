using System;
using System.Windows;
using System.Windows.Media;

namespace DesktopWidgets.Infrastructure;

/// <summary>
/// Centralized dynamic brush palette for Dark & Light color schemes across all 7 widgets,
/// SettingsWindow, and QuickAddEventWindow. Updates Application.Current.Resources in place
/// so DynamicResource bindings repaint instantaneously during live theme preview.
/// </summary>
public static class ThemePalette
{
    public static bool IsLight(string? colorScheme)
        => string.Equals(colorScheme, "light", StringComparison.OrdinalIgnoreCase);

    public static void Apply(string? colorScheme)
    {
        var res = Application.Current?.Resources;
        if (res is null) return;

        bool light = IsLight(colorScheme);

        if (light)
        {
            SetBrush(res, "ThemeTextPrimary", Color.FromRgb(0x1C, 0x1C, 0x1E));
            SetBrush(res, "ThemeTextSecondary", Color.FromRgb(0x3A, 0x3A, 0x40));
            SetBrush(res, "ThemeTextMuted", Color.FromRgb(0x5E, 0x5E, 0x66));
            SetBrush(res, "ThemeIconBrush", Color.FromRgb(0x24, 0x24, 0x28));
            SetBrush(res, "ThemeCardEdgeBrush", Color.FromArgb(0x26, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeSectionBgBrush", Color.FromArgb(0x12, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeSectionBorderBrush", Color.FromArgb(0x1C, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeControlBgBrush", Color.FromArgb(0x16, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeControlHoverBrush", Color.FromArgb(0x24, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeControlPressedBrush", Color.FromArgb(0x34, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeControlBorderBrush", Color.FromArgb(0x28, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeTrackBgBrush", Color.FromArgb(0x28, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeSeekFillBrush", Color.FromRgb(0x1C, 0x1C, 0x1E));
            SetBrush(res, "ThemeAccentBrush", Color.FromRgb(0x00, 0x7A, 0xFF));
            SetBrush(res, "ThemeAccentSoftBrush", Color.FromArgb(0x2A, 0x00, 0x7A, 0xFF));
            SetBrush(res, "ThemeAccentSoftHoverBrush", Color.FromArgb(0x40, 0x00, 0x7A, 0xFF));
            SetBrush(res, "ThemeLinkBrush", Color.FromRgb(0x00, 0x5E, 0xC4));
            SetBrush(res, "ThemeLinkHoverBrush", Color.FromRgb(0x00, 0x3D, 0x8F));
            SetBrush(res, "ThemeErrorBrush", Color.FromRgb(0xC6, 0x28, 0x28));
            SetBrush(res, "ThemeCoverPlaceholderBg", Color.FromArgb(0x14, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeResizeGripBrush", Color.FromRgb(0x48, 0x48, 0x50));
            SetBrush(res, "ThemeSizeBadgeBg", Color.FromArgb(0xE2, 0xF5, 0xF5, 0xF7));
            SetBrush(res, "ThemeSizeBadgeFg", Color.FromRgb(0x1C, 0x1C, 0x1E));
            SetBrush(res, "ThemeSelectionBrush", Color.FromArgb(0x44, 0x00, 0x7A, 0xFF));
            SetBrush(res, "ThemeComboPopupBg", Color.FromRgb(0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeComboPopupBorder", Color.FromArgb(0x28, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeComboItemHoverBg", Color.FromArgb(0x14, 0x00, 0x7A, 0xFF));
            SetBrush(res, "ThemeComboItemSelectedBg", Color.FromArgb(0x24, 0x00, 0x7A, 0xFF));
            SetBrush(res, "ThemeScrollThumbBrush", Color.FromArgb(0x3E, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeScrollThumbHoverBrush", Color.FromArgb(0x60, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeCheckBoxBgBrush", Color.FromArgb(0x0C, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeCheckBoxBorderBrush", Color.FromArgb(0x4D, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeHoverRowBgBrush", Color.FromArgb(0x14, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeHoverFillBrush", Color.FromArgb(0x0E, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeHoverOutlineBrush", Color.FromArgb(0x48, 0x00, 0x00, 0x00));
            SetBrush(res, "ThemeInputBgBrush", Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeCaretBrush", Color.FromRgb(0x1C, 0x1C, 0x1E));
        }
        else
        {
            SetBrush(res, "ThemeTextPrimary", Color.FromRgb(0xF5, 0xF8, 0xFF));
            SetBrush(res, "ThemeTextSecondary", Color.FromRgb(0xC8, 0xD5, 0xEA));
            SetBrush(res, "ThemeTextMuted", Color.FromRgb(0x98, 0xAB, 0xC9));
            SetBrush(res, "ThemeIconBrush", Color.FromRgb(0xDC, 0xE6, 0xFA));
            SetBrush(res, "ThemeCardEdgeBrush", Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeSectionBgBrush", Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeSectionBorderBrush", Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeControlBgBrush", Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeControlHoverBrush", Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeControlPressedBrush", Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeControlBorderBrush", Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeTrackBgBrush", Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeSeekFillBrush", Color.FromRgb(0xF5, 0xF8, 0xFF));
            SetBrush(res, "ThemeAccentBrush", Color.FromRgb(0x4C, 0x86, 0xF0));
            SetBrush(res, "ThemeAccentSoftBrush", Color.FromArgb(0x4D, 0x6C, 0xA8, 0xFF));
            SetBrush(res, "ThemeAccentSoftHoverBrush", Color.FromArgb(0x6E, 0x6C, 0xA8, 0xFF));
            SetBrush(res, "ThemeLinkBrush", Color.FromRgb(0xA9, 0xC8, 0xFF));
            SetBrush(res, "ThemeLinkHoverBrush", Color.FromRgb(0xDC, 0xEB, 0xFF));
            SetBrush(res, "ThemeErrorBrush", Color.FromRgb(0xFF, 0xB8, 0xA8));
            SetBrush(res, "ThemeCoverPlaceholderBg", Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeResizeGripBrush", Color.FromRgb(0xD8, 0xE4, 0xFA));
            SetBrush(res, "ThemeSizeBadgeBg", Color.FromArgb(0xC0, 0x12, 0x19, 0x26));
            SetBrush(res, "ThemeSizeBadgeFg", Color.FromRgb(0xF4, 0xF8, 0xFF));
            SetBrush(res, "ThemeSelectionBrush", Color.FromArgb(0x55, 0x5B, 0x9B, 0xFF));
            SetBrush(res, "ThemeComboPopupBg", Color.FromRgb(0x23, 0x26, 0x2F));
            SetBrush(res, "ThemeComboPopupBorder", Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeComboItemHoverBg", Color.FromArgb(0x26, 0x6C, 0xA8, 0xFF));
            SetBrush(res, "ThemeComboItemSelectedBg", Color.FromArgb(0x44, 0x6C, 0xA8, 0xFF));
            SetBrush(res, "ThemeScrollThumbBrush", Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeScrollThumbHoverBrush", Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeCheckBoxBgBrush", Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeCheckBoxBorderBrush", Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeHoverRowBgBrush", Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeHoverFillBrush", Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeHoverOutlineBrush", Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeInputBgBrush", Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            SetBrush(res, "ThemeCaretBrush", Color.FromRgb(0xFF, 0xFF, 0xFF));
        }
    }

    public static SolidColorBrush GetBrush(string key, Color fallback)
    {
        if (Application.Current?.Resources[key] is SolidColorBrush b) return b;
        return new SolidColorBrush(fallback);
    }

    public static Color GetPrimaryInk(bool isLight)
        => isLight ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF5, 0xF8, 0xFF);

    public static Color GetSecondaryInk(bool isLight)
        => isLight ? Color.FromRgb(0x3A, 0x3A, 0x40) : Color.FromRgb(0xC8, 0xD5, 0xEA);

    public static Color GetContrastShadow(bool isLight)
        => isLight ? Colors.Transparent : Color.FromArgb(0x6E, 0x00, 0x0A, 0x1C);

    private static void SetBrush(ResourceDictionary res, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }
}

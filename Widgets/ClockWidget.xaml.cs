using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Services;
using Microsoft.Win32;

namespace DesktopWidgets.Widgets;

public partial class ClockWidget : WidgetWindowBase
{
    private static readonly FontFamily DosisFont = new("pack://application:,,,/Assets/Fonts/#Dosis");
    private static readonly FontFamily SegoeFont = new("Segoe UI Variable Display, Segoe UI Variable Text, Segoe UI");

    public override string WidgetKey => "clock";

    // Analog mode with Acrylic/Solid/HighContrast uses a native DWM window clipped to a squircle via SetWindowRgn.
    // Digital mode and Transparent Analog stay pure floating layered windows (AllowsTransparency=true).
    public static bool NeedsAnalogCardSurface(string? clockStyle, string? backgroundStyle)
        => string.Equals(clockStyle, "analog", StringComparison.OrdinalIgnoreCase)
           && !string.Equals(AcrylicHelper.NormalizeStyle(backgroundStyle), "transparent", StringComparison.OrdinalIgnoreCase);

    protected override bool UseThemedSurface => NeedsAnalogCardSurface(Settings.Current.ClockStyle, Settings.Current.BackgroundStyle);
    protected override bool DesiredLayeredTransparency => !UseThemedSurface;
    protected override bool IsPositionFixed => !Settings.Current.ClockAllowMove;

    private readonly ClockService _clockService;
    private readonly string _dataDir;

    public ClockWidget(SettingsService settings, ClockService clockService) : base(settings)
    {
        InitializeComponent();
        _clockService = clockService;
        _dataDir = settings.DataDirectory;

        _clockService.Updated += OnClockUpdated;
        SizeChanged += (_, _) =>
        {
            if (!Settings.Current.ClockAllowMove) ApplyDefaultPosition();
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        ApplyClockConfig(
            settings.Current.ClockStyle,
            settings.Current.Clock24Hour,
            settings.Current.ClockShowSeconds,
            settings.Current.ClockFontPreset,
            settings.Current.ClockColorHex,
            settings.Current.ClockScalePercent,
            settings.Current.ColorScheme,
            settings.Current.BackgroundStyle,
            settings.Current.GlassOpacityPercent);
    }

    protected override void OnThemeChanged(string colorScheme, string backgroundStyle, int opacityPercent, string cornerStyle)
    {
        ApplyClockConfig(
            Settings.Current.ClockStyle,
            Settings.Current.Clock24Hour,
            Settings.Current.ClockShowSeconds,
            Settings.Current.ClockFontPreset,
            Settings.Current.ClockColorHex,
            Settings.Current.ClockScalePercent,
            colorScheme,
            backgroundStyle,
            opacityPercent,
            cornerStyle);
    }

    private void BuildAppleAnalogDial(bool isLight, bool isTransparent, Color accentColor)
    {
        bool showLightHaloFreeShadow = isTransparent && !isLight;
        TicksHost.Children.Clear();
        ShadowTicksHost.Children.Clear();
        ShadowTicksHost.Visibility = showLightHaloFreeShadow ? Visibility.Visible : Visibility.Collapsed;

        const double center = 97.0;
        Color primaryInk = isLight ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF5, 0xF5, 0xF7);
        Color minorTick = isLight
            ? Color.FromArgb(isTransparent ? (byte)0x9E : (byte)0x5C, 0x1C, 0x1C, 0x1E)
            : Color.FromArgb(isTransparent ? (byte)0x90 : (byte)0x54, 0xFF, 0xFF, 0xFF);
        Color majorTick = isLight
            ? Color.FromArgb(0xEC, 0x1C, 0x1C, 0x1E)
            : Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF);
        Color shadowColor = ThemePalette.GetContrastShadow(isLight);

        var minorBrush = new SolidColorBrush(minorTick); minorBrush.Freeze();
        var majorBrush = new SolidColorBrush(majorTick); majorBrush.Freeze();
        var numBrush = new SolidColorBrush(accentColor); numBrush.Freeze();
        var shadowBrush = new SolidColorBrush(shadowColor); shadowBrush.Freeze();

        // 60 crisp minute tick marks (every 5th hour mark thicker & brighter).
        for (int i = 0; i < 60; i++)
        {
            bool isHour = (i % 5) == 0;
            double tw = isHour ? 2.1 : 1.05;
            double th = isHour ? 7.5 : 4.2;
            const double r = 81.5;

            double angleDeg = i * 6.0;
            double angleRad = (angleDeg - 90.0) * Math.PI / 180.0;
            double x = center + Math.Cos(angleRad) * r;
            double y = center + Math.Sin(angleRad) * r;

            var tick = new Rectangle
            {
                Width = tw,
                Height = th,
                RadiusX = tw / 2.0,
                RadiusY = tw / 2.0,
                Fill = isHour ? majorBrush : minorBrush,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(angleDeg)
            };
            Canvas.SetLeft(tick, x - tw / 2.0);
            Canvas.SetTop(tick, y - th / 2.0);
            TicksHost.Children.Add(tick);

            if (showLightHaloFreeShadow && isHour)
            {
                var st = new Rectangle
                {
                    Width = tw,
                    Height = th,
                    RadiusX = tw / 2.0,
                    RadiusY = tw / 2.0,
                    Fill = shadowBrush,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = new RotateTransform(angleDeg)
                };
                Canvas.SetLeft(st, x - tw / 2.0);
                Canvas.SetTop(st, y - th / 2.0 + 1.0);
                ShadowTicksHost.Children.Add(st);
            }
        }

        // Clean sans-serif numerals 1..12 centered mathematically around the dial.
        const double numRadius = 63.0;
        for (int h = 1; h <= 12; h++)
        {
            double angleRad = (h * 30.0 - 90.0) * Math.PI / 180.0;
            double nx = center + Math.Cos(angleRad) * numRadius;
            double ny = center + Math.Sin(angleRad) * numRadius;

            if (showLightHaloFreeShadow)
            {
                var stb = new TextBlock
                {
                    Text = h.ToString(),
                    FontFamily = SegoeFont,
                    FontSize = 15.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = shadowBrush,
                    TextAlignment = TextAlignment.Center,
                    Width = 26,
                    Height = 22
                };
                Canvas.SetLeft(stb, nx - 13);
                Canvas.SetTop(stb, ny - 9.4);
                ShadowTicksHost.Children.Add(stb);
            }

            var tb = new TextBlock
            {
                Text = h.ToString(),
                FontFamily = SegoeFont,
                FontSize = 15.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = numBrush,
                TextAlignment = TextAlignment.Center,
                Width = 26,
                Height = 22
            };
            Canvas.SetLeft(tb, nx - 13);
            Canvas.SetTop(tb, ny - 10.5);
            TicksHost.Children.Add(tb);
        }
    }

    public void ApplyClockConfig(
        string clockStyle,
        bool use24Hour,
        bool showSeconds,
        string fontPreset,
        string colorHex,
        int scalePercent,
        string? colorSchemeOverride = null,
        string? bgStyleOverride = null,
        int? opacityOverride = null,
        string? cornerOverride = null)
    {
        bool isAnalog = string.Equals(clockStyle, "analog", StringComparison.OrdinalIgnoreCase);
        string scheme = AcrylicHelper.NormalizeScheme(colorSchemeOverride ?? Settings.Current.ColorScheme);
        string bgStyle = AcrylicHelper.NormalizeStyle(bgStyleOverride ?? Settings.Current.BackgroundStyle);
        string corner = cornerOverride ?? Settings.Current.CornerStyle;
        bool isLight = scheme == "light";
        bool isTransparent = bgStyle == "transparent";
        int opacity = opacityOverride ?? Settings.Current.GlassOpacityPercent;

        DigitalPanel.Visibility = isAnalog ? Visibility.Collapsed : Visibility.Visible;
        AnalogPanel.Visibility = isAnalog ? Visibility.Visible : Visibility.Collapsed;

        double scale = Math.Clamp(scalePercent, 70, 130) / 100.0;

        Color fallbackInk = isLight ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xD2, 0xD7, 0xE0);
        Color mainColor = ParseColor(colorHex, fallbackInk);
        Color shadowColor = ThemePalette.GetContrastShadow(isLight);
        var fgBrush = new SolidColorBrush(mainColor); fgBrush.Freeze();
        var softBrush = new SolidColorBrush(Color.FromArgb(0xDC, mainColor.R, mainColor.G, mainColor.B)); softBrush.Freeze();
        var shBrush = new SolidColorBrush(shadowColor); shBrush.Freeze();

        // Digital styling
        double fontSize = Math.Round(150.0 * scale);
        double lineHeight = Math.Round(148.0 * scale);
        double dateSize = Math.Round(21.0 * scale);
        double dotW = Math.Round(15.0 * scale);
        double dotH = Math.Round(34.0 * scale);

        FontFamily family = ResolveFontFamily(fontPreset);
        FontWeight weight = fontPreset == "segoe" ? FontWeights.Bold : FontWeights.ExtraBold;
        double scaleX = fontPreset == "dosis" ? 0.92 : 1.0;

        HoursTextBlock.FontFamily = MinutesTextBlock.FontFamily = SecondsTextBlock.FontFamily = family;
        HoursShadowBlock.FontFamily = MinutesShadowBlock.FontFamily = SecondsShadowBlock.FontFamily = family;
        HoursTextBlock.FontWeight = MinutesTextBlock.FontWeight = weight;
        HoursShadowBlock.FontWeight = MinutesShadowBlock.FontWeight = weight;

        HoursTextBlock.FontSize = MinutesTextBlock.FontSize = fontSize;
        HoursShadowBlock.FontSize = MinutesShadowBlock.FontSize = fontSize;
        HoursTextBlock.LineHeight = MinutesTextBlock.LineHeight = lineHeight;
        HoursShadowBlock.LineHeight = MinutesShadowBlock.LineHeight = lineHeight;
        SecondsTextBlock.FontSize = SecondsShadowBlock.FontSize = Math.Round(68.0 * scale);
        AmPmTextBlock.FontSize = AmPmShadowBlock.FontSize = Math.Round(28.0 * scale);
        DateTextBlock.FontSize = DateShadowBlock.FontSize = dateSize;

        SecondsTextBlock.Visibility = (!isAnalog && showSeconds) ? Visibility.Visible : Visibility.Collapsed;
        SecondsShadowBlock.Visibility = (!isAnalog && showSeconds && !isLight) ? Visibility.Visible : Visibility.Collapsed;
        AmPmTextBlock.Visibility = (!isAnalog && !use24Hour) ? Visibility.Visible : Visibility.Collapsed;
        AmPmShadowBlock.Visibility = (!isAnalog && !use24Hour && !isLight) ? Visibility.Visible : Visibility.Collapsed;
        if (DigitsContainer.LayoutTransform is ScaleTransform st) st.ScaleX = scaleX;

        ColonTopFg.Width = ColonBotFg.Width = ColonTopSh.Width = ColonBotSh.Width = dotW;
        ColonTopFg.Height = ColonBotFg.Height = ColonTopSh.Height = ColonBotSh.Height = dotH;
        ColonTopFg.RadiusX = ColonTopFg.RadiusY = ColonBotFg.RadiusX = ColonBotFg.RadiusY = dotW / 2.0;
        ColonTopSh.RadiusX = ColonTopSh.RadiusY = ColonBotSh.RadiusX = ColonBotSh.RadiusY = dotW / 2.0;

        HoursTextBlock.Foreground = MinutesTextBlock.Foreground = fgBrush;
        SecondsTextBlock.Foreground = AmPmTextBlock.Foreground = softBrush;
        ColonTopFg.Fill = ColonBotFg.Fill = fgBrush;
        DateTextBlock.Foreground = softBrush;

        bool showDarkTextShadow = !isLight;
        HoursShadowBlock.Visibility = MinutesShadowBlock.Visibility = DateShadowBlock.Visibility = showDarkTextShadow ? Visibility.Visible : Visibility.Collapsed;
        ColonTopSh.Visibility = ColonBotSh.Visibility = showDarkTextShadow ? Visibility.Visible : Visibility.Collapsed;
        HoursShadowBlock.Foreground = MinutesShadowBlock.Foreground = SecondsShadowBlock.Foreground = AmPmShadowBlock.Foreground = DateShadowBlock.Foreground = shBrush;
        ColonTopSh.Fill = ColonBotSh.Fill = shBrush;

        // Analog Apple/macOS Sonoma squircle styling — fully adapts to ColorScheme + BackgroundStyle!
        AnalogScaleTransform.ScaleX = AnalogScaleTransform.ScaleY = scale;
        Color primaryInk = isLight ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF8, 0xFA, 0xFF);
        Color centerCut = bgStyle switch
        {
            "solid" => isLight ? Color.FromRgb(0xF2, 0xF2, 0xF7) : Color.FromRgb(0x1C, 0x1E, 0x24),
            "highcontrast" => isLight ? Colors.White : Colors.Black,
            _ => isLight ? Color.FromRgb(0xE8, 0xEC, 0xF2) : Color.FromRgb(0x1C, 0x22, 0x2D)
        };

        Brush cardFill = bgStyle switch
        {
            "solid" => new SolidColorBrush(isLight ? Color.FromRgb(0xF2, 0xF2, 0xF7) : Color.FromRgb(0x1C, 0x1E, 0x24)),
            "highcontrast" => new SolidColorBrush(isLight ? Colors.White : Colors.Black),
            // Acrylic uses native DWM blur beneath #01000000 (zero opaque cover!); Transparent is 100% invisible.
            _ => new SolidColorBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00))
        };
        Brush cardBorder = isTransparent
            ? Brushes.Transparent
            : new SolidColorBrush(isLight ? Color.FromArgb(0x28, 0x00, 0x00, 0x00) : Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF));

        // Match AnalogSquircle corners cleanly to native Windows 11 DWM corner radius in card modes
        // so there are zero double-corner artifacts around Acrylic blur!
        double cardCorner = isTransparent ? 38.0 : AcrylicHelper.ToInnerCornerRadius(corner);
        AnalogSquircle.CornerRadius = new CornerRadius(cardCorner);
        AnalogSquircle.Background = cardFill;
        AnalogSquircle.BorderBrush = cardBorder;
        AnalogSquircle.BorderThickness = new Thickness(isTransparent ? 0 : 1);
        DialRing.Visibility = isTransparent ? Visibility.Collapsed : Visibility.Visible;
        DialRing.Stroke = new SolidColorBrush(isLight ? Color.FromArgb(0x18, 0x00, 0x00, 0x00) : Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));

        var handBrush = new SolidColorBrush(primaryInk); handBrush.Freeze();
        HourHand.Fill = MinuteHand.Fill = CenterOuterPin.Fill = handBrush;
        CenterInnerDot.Fill = new SolidColorBrush(isTransparent ? Color.FromArgb(0xFF, 0xFF, 0x9F, 0x0A) : centerCut);
        SecondHand.Visibility = CenterOrangePin.Visibility = showSeconds ? Visibility.Visible : Visibility.Collapsed;

        bool showAnalogShadow = isTransparent && !isLight;
        HourHandShadow.Visibility = MinuteHandShadow.Visibility = showAnalogShadow ? Visibility.Visible : Visibility.Collapsed;
        HourHandShadow.Fill = MinuteHandShadow.Fill = shBrush;

        AnalogDateText.Foreground = new SolidColorBrush(Color.FromArgb(isTransparent ? (byte)0xF0 : (byte)0xBE, primaryInk.R, primaryInk.G, primaryInk.B));
        AnalogDateShadow.Foreground = shBrush;
        AnalogDateShadow.Visibility = showAnalogShadow ? Visibility.Visible : Visibility.Collapsed;

        BuildAppleAnalogDial(isLight, isTransparent, mainColor);

        if (!AllowsTransparency && isAnalog && !isTransparent)
        {
            AcrylicHelper.ApplyWindowChromeTheme(this, scheme, bgStyle, opacity, corner);
        }

        _clockService.Configure(use24Hour, tickEverySecond: showSeconds);
        UpdateClockText(_clockService.GetCurrent());

        Dispatcher.BeginInvoke(() =>
        {
            if (!Settings.Current.ClockAllowMove) ApplyDefaultPosition();
        });
    }

    private FontFamily ResolveFontFamily(string preset)
    {
        string normalized = SettingsService.NormalizeClockFontPreset(preset);
        if (string.Equals(normalized, "segoe", StringComparison.OrdinalIgnoreCase)) return SegoeFont;
        if (normalized.StartsWith("system:", StringComparison.OrdinalIgnoreCase))
        {
            string fontName = normalized["system:".Length..].Trim();
            if (!string.IsNullOrEmpty(fontName)) return new FontFamily(fontName);
        }
        if (string.Equals(normalized, "custom", StringComparison.OrdinalIgnoreCase))
        {
            var custom = TryLoadCustomFont();
            if (custom is not null) return custom;
        }
        return DosisFont;
    }

    private FontFamily? TryLoadCustomFont()
    {
        string customPath = System.IO.Path.Combine(_dataDir, "custom_clock_font.ttf");
        if (!File.Exists(customPath)) return null;
        try { return Fonts.GetFontFamilies(customPath).FirstOrDefault(); }
        catch { return null; }
    }

    private static Color ParseColor(string hex, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return fallback; }
    }

    public void RefreshLocalization() => _clockService.RefreshNow();

    public override void ApplyDefaultPosition()
    {
        Rect work = SystemParameters.WorkArea;
        double width = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        if (width <= 0) width = 260;

        Left = work.Left + (work.Width - width) / 2.0;
        Top = work.Top + 20;
    }

    private void OnClockUpdated(ClockSnapshot snapshot) => Dispatcher.BeginInvoke(() => UpdateClockText(snapshot));

    private void UpdateClockText(ClockSnapshot s)
    {
        DateTextBlock.Text = DateShadowBlock.Text = s.DateText;
        // Keep the analog dial date complication short & crisp (e.g. "29 дек" / "Dec 29").
        string shortDate = DateTime.Now.ToString("d MMM", Loc.DateCulture).TrimEnd('.');
        AnalogDateText.Text = AnalogDateShadow.Text = shortDate;
        HoursTextBlock.Text = HoursShadowBlock.Text = s.Hours;
        MinutesTextBlock.Text = MinutesShadowBlock.Text = s.Minutes;
        SecondsTextBlock.Text = SecondsShadowBlock.Text = $":{s.Seconds}";
        AmPmTextBlock.Text = AmPmShadowBlock.Text = s.AmPm;
        HourHandRotate.Angle = HourHandShadowRotate.Angle = s.HourAngle;
        MinuteHandRotate.Angle = MinuteHandShadowRotate.Angle = s.MinuteAngle;
        SecondHandRotate.Angle = s.SecondAngle;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!Settings.Current.ClockAllowMove) ApplyDefaultPosition();
            SendToDesktopBottom();
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        _clockService.Updated -= OnClockUpdated;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        base.OnClosed(e);
    }
}

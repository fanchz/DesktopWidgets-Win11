using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;
using Microsoft.Win32;

namespace DesktopWidgets.Widgets;

public partial class SettingsWindow : Window
{
    private sealed record ComboOption(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly string[] DarkSwatches = { "#D2D7E0", "#FFFFFF", "#F0E8D8", "#C2DCFF", "#CFEAD8" };
    private static readonly string[] LightSwatches = { "#1C1C1E", "#2C3E50", "#0055CC", "#2E5E4E", "#636366" };

    private readonly SettingsService _settings;
    private readonly IReadOnlyList<CalendarListEntryInfo> _calendars;
    private readonly Action _onPreviewLanguage;
    private readonly Action<string, string, int, string, string?> _onPreviewTheme;
    private readonly Action<string, bool, bool, string, string, int, string, string, int> _onPreviewClock;
    private readonly Action<bool> _onSettingsApplied;
    private readonly Action _onResetPositions;

    private readonly string _origLang;
    private readonly string _origScheme;
    private readonly string _origBgStyle;
    private readonly string _origCorner;
    private readonly int _origOpacity;
    private readonly string _origClockStyle;
    private readonly bool _origClock24h;
    private readonly bool _origClockSec;
    private readonly string _origClockFont;
    private readonly string _origClockColor;
    private readonly int _origClockScale;

    private string _selectedClockColor;
    private readonly List<(string CalendarId, CheckBox Box)> _calendarChecks = new();
    private bool _saved;
    private bool _initialized;

    public SettingsWindow(
        SettingsService settings,
        IReadOnlyList<CalendarListEntryInfo> calendars,
        Action onPreviewLanguage,
        Action<string, string, int, string, string?> onPreviewTheme,
        Action<string, bool, bool, string, string, int, string, string, int> onPreviewClock,
        Action<bool> onSettingsApplied,
        Action onResetPositions)
    {
        InitializeComponent();
        _settings = settings;
        _calendars = calendars;
        _onPreviewLanguage = onPreviewLanguage;
        _onPreviewTheme = onPreviewTheme;
        _onPreviewClock = onPreviewClock;
        _onSettingsApplied = onSettingsApplied;
        _onResetPositions = onResetPositions;

        var cur = _settings.Current;
        _origLang = cur.Language;
        _origScheme = AcrylicHelper.NormalizeScheme(cur.ColorScheme);
        _origBgStyle = AcrylicHelper.NormalizeStyle(cur.BackgroundStyle);
        _origCorner = cur.CornerStyle;
        _origOpacity = cur.GlassOpacityPercent;
        _origClockStyle = cur.ClockStyle;
        _origClock24h = cur.Clock24Hour;
        _origClockSec = cur.ClockShowSeconds;
        _origClockFont = cur.ClockFontPreset;
        _origClockColor = cur.ClockColorHex;
        _origClockScale = cur.ClockScalePercent;
        _selectedClockColor = _origClockColor;

        SourceInitialized += (_, _) => ApplyDialogChrome(_origScheme, _origBgStyle, _origOpacity, _origCorner);
        Closed += (_, _) =>
        {
            if (!_saved)
            {
                Loc.SetLanguage(_origLang);
                _onPreviewLanguage();
                ThemePalette.Apply(_origScheme);
                _onPreviewTheme(_origScheme, _origBgStyle, _origOpacity, _origCorner, _origClockStyle);
                _onPreviewClock(_origClockStyle, _origClock24h, _origClockSec, _origClockFont, _origClockColor, _origClockScale, _origScheme, _origBgStyle, _origOpacity);
            }
        };

        LanguageCombo.ItemsSource = new[]
        {
            new ComboOption("auto", "Auto (Windows)"),
            new ComboOption("en", "English"),
            new ComboOption("ru", "Русский")
        };
        LanguageCombo.SelectedValuePath = "Key";
        LanguageCombo.SelectedValue = _origLang;

        PopulateThemeCombos(_origScheme, _origBgStyle, _origCorner);
        GlassOpacitySlider.Value = _origOpacity;
        GlassOpacityValueText.Text = $"{_origOpacity}%";

        ShowClockCheck.IsChecked = cur.ShowClockWidget;
        ShowMediaCheck.IsChecked = cur.ShowMediaWidget;
        ShowCalendarCheck.IsChecked = cur.ShowCalendarWidget;
        ShowBatteryCheck.IsChecked = cur.ShowBatteryWidget;
        ShowNotesCheck.IsChecked = cur.ShowNotesWidget;
        ShowSearchCheck.IsChecked = cur.ShowSearchWidget;
        ShowSysMonCheck.IsChecked = cur.ShowSystemMonitorWidget;

        PopulateClockStyleCombo(_origClockStyle);
        Clock24HourCheck.IsChecked = _origClock24h;
        ClockShowSecondsCheck.IsChecked = _origClockSec;
        ClockAllowMoveCheck.IsChecked = cur.ClockAllowMove;
        UpdateClock24hVisibility(_origClockStyle);
        PopulateFontPresets(_origClockFont);
        PopulateClockSwatches(_origScheme);
        ClockScaleSlider.Value = _origClockScale;
        ClockScaleValueText.Text = $"{_origClockScale}%";

        LockWidgetsCheck.IsChecked = cur.LockWidgets;
        SnapToGridCheck.IsChecked = cur.SnapToGrid;
        GridSizeBox.Text = cur.GridSize.ToString();
        ShowMediaProgressBarCheck.IsChecked = cur.ShowMediaProgressBar;
        AutoHideMediaCheck.IsChecked = cur.AutoHideMediaWhenIdle;
        StartupCheck.IsChecked = StartupService.IsEnabled();

        SearchEngineCombo.ItemsSource = new[]
        {
            new ComboOption("google", "Google"),
            new ComboOption("yandex", "Yandex"),
            new ComboOption("duckduckgo", "DuckDuckGo"),
            new ComboOption("bing", "Bing"),
            new ComboOption("perplexity", "Perplexity")
        };
        SearchEngineCombo.SelectedValuePath = "Key";
        SearchEngineCombo.SelectedValue = cur.SearchEngine;

        CalendarRefreshBox.Text = cur.CalendarRefreshMinutes.ToString();
        HideDisconnectedCheck.IsChecked = cur.HideDisconnectedDevices;
        LowBatteryAlertCheck.IsChecked = cur.LowBatteryNotifications;
        LowBatteryThresholdCombo.ItemsSource = new[] { 15, 20 };
        LowBatteryThresholdCombo.SelectedItem = cur.LowBatteryThreshold <= 15 ? 15 : 20;
        DualSenseFullBtCheck.IsChecked = cur.DualSenseFullBtReports;

        ApplyLocalization();
        PopulateCalendars();
        UpdateGlassSliderVisibility(_origBgStyle);
        _initialized = true;
    }

    private void ApplyDialogChrome(string scheme, string bgStyle, int opacity, string corner)
    {
        ThemePalette.Apply(scheme);
        string effectiveBg = bgStyle == "transparent" ? "acrylic" : bgStyle;
        if (WindowChrome.GetWindowChrome(this) is { } chrome)
        {
            chrome.CornerRadius = new CornerRadius(AcrylicHelper.ToInnerCornerRadius(corner));
        }
        AcrylicHelper.ApplyWindowChromeTheme(this, scheme, effectiveBg, opacity, corner);
        var (bg, border, thick) = AcrylicHelper.GetSurfaceBrushes(scheme, effectiveBg, false);
        DialogBorder.Background = bg;
        DialogBorder.BorderBrush = border;
        DialogBorder.BorderThickness = thick;
        DialogBorder.CornerRadius = new CornerRadius(AcrylicHelper.ToInnerCornerRadius(corner));
    }

    private void PopulateThemeCombos(string scheme, string bgStyle, string corner)
    {
        ColorSchemeCombo.ItemsSource = new[]
        {
            new ComboOption("dark", Loc.Pick("Dark", "Тёмная")),
            new ComboOption("light", Loc.Pick("Light", "Светлая"))
        };
        ColorSchemeCombo.SelectedValuePath = "Key";
        ColorSchemeCombo.SelectedValue = AcrylicHelper.NormalizeScheme(scheme);

        bool light = AcrylicHelper.NormalizeScheme(scheme) == "light";
        BackgroundStyleCombo.ItemsSource = new[]
        {
            new ComboOption("acrylic", "Acrylic"),
            new ComboOption("solid", Loc.Pick("Solid", "Сплошной")),
            new ComboOption("highcontrast", light ? Loc.Pick("Pure White", "Чисто-белый") : Loc.Pick("OLED Black", "OLED Black")),
            new ComboOption("transparent", Loc.Pick("Transparent", "Прозрачный"))
        };
        BackgroundStyleCombo.SelectedValuePath = "Key";
        BackgroundStyleCombo.SelectedValue = AcrylicHelper.NormalizeStyle(bgStyle);

        CornerCombo.ItemsSource = new[]
        {
            new ComboOption("standard", Loc.Pick("Standard (Win11)", "Стандартные")),
            new ComboOption("small", Loc.Pick("Small", "Малые")),
            new ComboOption("sharp", Loc.Pick("Sharp", "Острые"))
        };
        CornerCombo.SelectedValuePath = "Key";
        CornerCombo.SelectedValue = corner;
    }

    private void PopulateClockSwatches(string scheme)
    {
        ClockSwatchesHost.Children.Clear();
        bool light = AcrylicHelper.NormalizeScheme(scheme) == "light";
        string[] palette = light ? LightSwatches : DarkSwatches;
        Brush borderBrush = new SolidColorBrush(light ? Color.FromArgb(0x45, 0x00, 0x00, 0x00) : Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));

        foreach (string hex in palette)
        {
            Brush fill;
            try { fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
            catch { fill = Brushes.Gray; }

            var btn = new Button
            {
                Tag = hex,
                Width = 22,
                Height = 22,
                Margin = new Thickness(4, 0, 0, 0),
                Background = fill,
                BorderBrush = string.Equals(_selectedClockColor, hex, StringComparison.OrdinalIgnoreCase)
                    ? ThemePalette.GetBrush("ThemeAccentBrush", Color.FromRgb(0x4C, 0x86, 0xF0))
                    : borderBrush,
                BorderThickness = new Thickness(string.Equals(_selectedClockColor, hex, StringComparison.OrdinalIgnoreCase) ? 2 : 1),
                Cursor = Cursors.Hand
            };
            btn.Click += ClockColorSwatch_Click;
            ClockSwatchesHost.Children.Add(btn);
        }
    }

    private void PopulateClockStyleCombo(string style)
    {
        ClockStyleCombo.ItemsSource = new[]
        {
            new ComboOption("digital", Loc.Pick("Digital", "Цифровые")),
            new ComboOption("analog", Loc.Pick("Analog", "Аналоговые"))
        };
        ClockStyleCombo.SelectedValuePath = "Key";
        ClockStyleCombo.SelectedValue = style;
    }

    private static readonly string[] CuratedSystemFonts =
    {
        "Segoe UI",
        "Bahnschrift",
        "Arial Rounded MT Bold",
        "Consolas"
    };

    private void PopulateFontPresets(string selected)
    {
        var items = new List<ComboOption>
        {
            new("dosis", "Dosis ExtraBold"),
            new("segoe", "Segoe UI Variable Display")
        };

        var installed = Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (string fontName in CuratedSystemFonts)
        {
            if (installed.Contains(fontName))
            {
                items.Add(new ComboOption($"system:{fontName}", fontName));
            }
        }

        items.Add(new ComboOption("custom", Loc.Pick("Custom (.ttf)", "Свой шрифт (.ttf)")));

        string normalized = SettingsService.NormalizeClockFontPreset(selected);
        ClockFontCombo.ItemsSource = items;
        ClockFontCombo.SelectedValuePath = "Key";
        ClockFontCombo.SelectedValue = normalized;
        if (ClockFontCombo.SelectedIndex < 0) ClockFontCombo.SelectedIndex = 0;
    }

    private void ApplyLocalization()
    {
        Title = Loc.Pick("Settings — Desktop Widgets", "Настройки — Desktop Widgets");
        HeaderTitle.Text = Loc.Pick("Widget Settings", "Настройки виджетов");
        LanguageLabel.Text = Loc.Pick("Language", "Язык интерфейса");
        ColorSchemeLabel.Text = Loc.Pick("Theme", "Тема");
        BackgroundStyleLabel.Text = Loc.Pick("Background style", "Стиль фона");
        CornerLabel.Text = Loc.Pick("Corner rounding", "Скругление углов");
        GlassLabel.Text = Loc.Pick("Glass opacity", "Плотность стекла");

        WidgetsSectionLabel.Text = Loc.Pick("Active widgets", "Активные виджеты");
        ShowClockCheck.Content = Loc.Pick("Clock", "Часы");
        ShowMediaCheck.Content = Loc.Pick("Media Player", "Медиаплеер");
        ShowCalendarCheck.Content = Loc.CalendarTitle;
        ShowBatteryCheck.Content = Loc.BatteryTitle;
        ShowNotesCheck.Content = Loc.NotesTitle;
        ShowSearchCheck.Content = Loc.Pick("Web Search", "Поиск");
        ShowSysMonCheck.Content = Loc.SysMonTitle;

        ClockSectionLabel.Text = Loc.Pick("Clock appearance", "Внешний вид часов");
        ClockStyleLabel.Text = Loc.Pick("Style", "Стиль");
        Clock24HourCheck.Content = Loc.Pick("24-hour format", "Формат 24 ч");
        ClockShowSecondsCheck.Content = Loc.Pick("Show seconds", "Показывать секунды");
        ClockAllowMoveCheck.Content = Loc.Pick("Allow moving clock", "Разрешить перемещение часов");
        ClockColorLabel.Text = Loc.Pick("Color", "Цвет");
        ClockScaleLabel.Text = Loc.Pick("Size", "Размер");

        LockWidgetsCheck.Content = Loc.Pick("Lock widget positions", "Заблокировать перемещение");
        SnapToGridCheck.Content = Loc.Pick("Soft snap to grid & edges", "Привязка к сетке и краям");
        GridStepLabel.Text = Loc.Pick("Grid step (px):", "Шаг сетки (px):");
        ShowMediaProgressBarCheck.Content = Loc.Pick("Show media progress bar", "Прогресс-бар в плеере");
        AutoHideMediaCheck.Content = Loc.Pick("Auto-hide media when idle", "Автоскрытие плеера в простое");
        SearchEngineLabel.Text = Loc.Pick("Search engine", "Поисковик");
        StartupCheck.Content = Loc.Pick("Start with Windows", "Автозапуск с Windows");

        CalendarSectionLabel.Text = Loc.CalendarTitle;
        CalendarRefreshLabel.Text = Loc.Pick("Refresh (min):", "Обновлять (мин):");
        NoCalendarsText.Text = Loc.Pick("Connect Google Calendar in the widget to pick calendars.", "Подключите Google Календарь в виджете, чтобы выбрать календари.");

        HideDisconnectedCheck.Content = Loc.Pick("Hide offline battery devices", "Скрывать отключённые устройства");
        LowBatteryAlertCheck.Content = Loc.Pick("Low battery notifications", "Уведомлять о низком заряде");
        DualSenseFullBtCheck.Content = Loc.Pick("DualSense: full BT reports (0x05)", "DualSense: полные отчёты BT (0x05)");
        DualSenseHintText.Text = Loc.Pick(
            "Enabled by default for Bluetooth battery. Disable if an older DirectInput game stops seeing the controller.",
            "Включено по умолчанию для заряда по Bluetooth. Выключите, если старая DirectInput-игра не видит геймпад.");

        ResetBtn.Content = Loc.Pick("Reset positions", "Сбросить позиции");
        CancelBtn.Content = Loc.Pick("Cancel", "Отмена");
        SaveBtn.Content = Loc.Pick("Save", "Сохранить");
    }

    private void PopulateCalendars()
    {
        CalendarsChecklistHost.Children.Clear();
        _calendarChecks.Clear();
        if (_calendars.Count == 0) { NoCalendarsText.Visibility = Visibility.Visible; return; }
        NoCalendarsText.Visibility = Visibility.Collapsed;

        var selectedSet = _settings.Current.SelectedCalendarIds.ToHashSet(StringComparer.Ordinal);
        foreach (var cal in _calendars)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            Brush dotBrush;
            try { dotBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(cal.BackgroundColor)); }
            catch { dotBrush = new SolidColorBrush(Color.FromRgb(0x5B, 0x9B, 0xFF)); }

            var cb = new CheckBox { IsChecked = selectedSet.Count > 0 ? selectedSet.Contains(cal.Id) : cal.IsPrimary, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(cb);
            row.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = dotBrush, Margin = new Thickness(6, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            var label = new TextBlock { Text = cal.IsPrimary ? $"{cal.Summary} {Loc.CalendarPrimarySuffix}" : cal.Summary, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
            row.Children.Add(label);
            CalendarsChecklistHost.Children.Add(row);
            _calendarChecks.Add((cal.Id, cb));
        }
    }

    private void UpdateGlassSliderVisibility(string bgStyle)
    {
        bool showGlass = AcrylicHelper.NormalizeStyle(bgStyle) == "acrylic";
        GlassRow.Visibility = GlassOpacitySlider.Visibility = showGlass ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        Loc.SetLanguage(LanguageCombo.SelectedValue as string ?? "auto");
        _initialized = false;
        string s = ColorSchemeCombo.SelectedValue as string ?? "dark";
        string b = BackgroundStyleCombo.SelectedValue as string ?? "acrylic";
        string c = CornerCombo.SelectedValue as string ?? "standard";
        string cs = ClockStyleCombo.SelectedValue as string ?? "digital";
        string cf = ClockFontCombo.SelectedValue as string ?? "dosis";
        PopulateThemeCombos(s, b, c);
        PopulateClockStyleCombo(cs);
        PopulateFontPresets(cf);
        ApplyLocalization();
        PopulateCalendars();
        _onPreviewLanguage();
        _initialized = true;
    }

    private void ColorScheme_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        string scheme = ColorSchemeCombo.SelectedValue as string ?? "dark";
        string bgStyle = BackgroundStyleCombo.SelectedValue as string ?? "acrylic";
        string corner = CornerCombo.SelectedValue as string ?? "standard";
        int opacity = (int)Math.Round(GlassOpacitySlider.Value);

        // Automatically switch clock color to high-contrast default when flipping Dark <-> Light
        // if the current color came from the opposite scheme's swatch palette.
        bool toLight = AcrylicHelper.NormalizeScheme(scheme) == "light";
        if (toLight && DarkSwatches.Contains(_selectedClockColor, StringComparer.OrdinalIgnoreCase))
        {
            _selectedClockColor = AcrylicHelper.DefaultClockColor("light");
        }
        else if (!toLight && LightSwatches.Contains(_selectedClockColor, StringComparer.OrdinalIgnoreCase))
        {
            _selectedClockColor = AcrylicHelper.DefaultClockColor("dark");
        }

        _initialized = false;
        PopulateThemeCombos(scheme, bgStyle, corner);
        PopulateClockSwatches(scheme);
        _initialized = true;

        ApplyDialogChrome(scheme, bgStyle, opacity, corner);
        _onPreviewTheme(scheme, bgStyle, opacity, corner, ClockStyleCombo.SelectedValue as string ?? "digital");
        PushClockPreview();
    }

    private void ThemePreview_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        string scheme = ColorSchemeCombo.SelectedValue as string ?? "dark";
        string bgStyle = BackgroundStyleCombo.SelectedValue as string ?? "acrylic";
        string corner = CornerCombo.SelectedValue as string ?? "standard";
        int opacity = (int)Math.Round(GlassOpacitySlider.Value);
        GlassOpacityValueText.Text = $"{opacity}%";
        UpdateGlassSliderVisibility(bgStyle);
        ApplyDialogChrome(scheme, bgStyle, opacity, corner);
        _onPreviewTheme(scheme, bgStyle, opacity, corner, ClockStyleCombo.SelectedValue as string ?? "digital");
        PushClockPreview();
    }

    private void UpdateClock24hVisibility(string style)
    {
        bool isDigital = !string.Equals(style, "analog", StringComparison.OrdinalIgnoreCase);
        Clock24HourCheck.Visibility = isDigital ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClockStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        UpdateClock24hVisibility(ClockStyleCombo.SelectedValue as string ?? "digital");
        PushClockPreview();
    }

    private void ClockColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex })
        {
            _selectedClockColor = hex;
            PopulateClockSwatches(ColorSchemeCombo.SelectedValue as string ?? "dark");
            PushClockPreview();
        }
    }

    private void BrowseFont_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = Loc.Pick("Select a TrueType Font (.ttf)", "Выберите шрифт TrueType (.ttf)"), Filter = "TrueType Font (*.ttf)|*.ttf" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            Directory.CreateDirectory(_settings.DataDirectory);
            File.Copy(dlg.FileName, Path.Combine(_settings.DataDirectory, "custom_clock_font.ttf"), overwrite: true);
            ClockFontCombo.SelectedValue = "custom";
            PushClockPreview();
        }
        catch { }
    }

    private void PushClockPreview()
    {
        string style = ClockStyleCombo.SelectedValue as string ?? "digital";
        bool use24h = Clock24HourCheck.IsChecked == true;
        bool showSec = ClockShowSecondsCheck.IsChecked == true;
        string font = ClockFontCombo.SelectedValue as string ?? "dosis";
        int scale = (int)Math.Round(ClockScaleSlider.Value);
        string scheme = ColorSchemeCombo.SelectedValue as string ?? "dark";
        string bgStyle = BackgroundStyleCombo.SelectedValue as string ?? "acrylic";
        int opacity = (int)Math.Round(GlassOpacitySlider.Value);
        ClockScaleValueText.Text = $"{scale}%";
        _onPreviewClock(style, use24h, showSec, font, _selectedClockColor, scale, scheme, bgStyle, opacity);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }
    private void ResetPositions_Click(object sender, RoutedEventArgs e) => _onResetPositions();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var cur = _settings.Current;
        bool calendarsChanged = false;

        cur.Language = LanguageCombo.SelectedValue as string ?? "auto";
        Loc.SetLanguage(cur.Language);
        cur.ColorScheme = AcrylicHelper.NormalizeScheme(ColorSchemeCombo.SelectedValue as string ?? "dark");
        cur.BackgroundStyle = AcrylicHelper.NormalizeStyle(BackgroundStyleCombo.SelectedValue as string ?? "acrylic");
        cur.CornerStyle = CornerCombo.SelectedValue as string ?? "standard";
        cur.GlassOpacityPercent = (int)Math.Round(GlassOpacitySlider.Value);

        cur.ShowClockWidget = ShowClockCheck.IsChecked == true;
        cur.ShowMediaWidget = ShowMediaCheck.IsChecked == true;
        cur.ShowCalendarWidget = ShowCalendarCheck.IsChecked == true;
        cur.ShowBatteryWidget = ShowBatteryCheck.IsChecked == true;
        cur.ShowNotesWidget = ShowNotesCheck.IsChecked == true;
        cur.ShowSearchWidget = ShowSearchCheck.IsChecked == true;
        cur.ShowSystemMonitorWidget = ShowSysMonCheck.IsChecked == true;

        cur.ClockStyle = ClockStyleCombo.SelectedValue as string ?? "digital";
        cur.Clock24Hour = Clock24HourCheck.IsChecked == true;
        cur.ClockShowSeconds = ClockShowSecondsCheck.IsChecked == true;
        cur.ClockAllowMove = ClockAllowMoveCheck.IsChecked == true;
        cur.ClockFontPreset = ClockFontCombo.SelectedValue as string ?? "dosis";
        cur.ClockColorHex = _selectedClockColor;
        cur.ClockScalePercent = (int)Math.Round(ClockScaleSlider.Value);

        cur.LockWidgets = LockWidgetsCheck.IsChecked == true;
        cur.SnapToGrid = SnapToGridCheck.IsChecked == true;
        if (int.TryParse(GridSizeBox.Text, out int gs)) cur.GridSize = Math.Clamp(gs, 4, 64);
        if (int.TryParse(CalendarRefreshBox.Text, out int rm)) cur.CalendarRefreshMinutes = Math.Clamp(rm, 1, 60);

        cur.ShowMediaProgressBar = ShowMediaProgressBarCheck.IsChecked == true;
        cur.AutoHideMediaWhenIdle = AutoHideMediaCheck.IsChecked == true;
        cur.SearchEngine = SearchEngineCombo.SelectedValue as string ?? "google";
        cur.HideDisconnectedDevices = HideDisconnectedCheck.IsChecked == true;
        cur.LowBatteryNotifications = LowBatteryAlertCheck.IsChecked == true;
        cur.LowBatteryThreshold = LowBatteryThresholdCombo.SelectedItem is int th ? th : 20;
        cur.DualSenseFullBtReports = DualSenseFullBtCheck.IsChecked == true;

        if (_calendarChecks.Count > 0)
        {
            var nextIds = _calendarChecks.Where(x => x.Box.IsChecked == true).Select(x => x.CalendarId).ToList();
            if (!nextIds.SequenceEqual(cur.SelectedCalendarIds, StringComparer.Ordinal))
            {
                cur.SelectedCalendarIds = nextIds;
                calendarsChanged = true;
            }
        }

        _settings.Save();
        StartupService.SetEnabled(StartupCheck.IsChecked == true);

        _saved = true;
        _onSettingsApplied(calendarsChanged);
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}

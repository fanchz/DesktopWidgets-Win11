using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Services;
using DesktopWidgets.Services.Battery;
using DesktopWidgets.Widgets;

namespace DesktopWidgets;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "Local\\DesktopWidgets_SingleInstance_v1";

    private Mutex? _mutex;
    private SettingsService? _settings;
    private TrayIconService? _tray;
    private SettingsWindow? _settingsWindow;

    // Lazy services & widgets: disabled widgets consume 0 RAM and 0 timers!
    private ClockService? _clockService;
    private MediaService? _mediaService;
    private GoogleCalendarService? _calendarService;
    private BatteryMonitorService? _batteryService;
    private SystemMonitorService? _sysMonService;

    private ClockWidget? _clockWidget;
    private MediaWidget? _mediaWidget;
    private CalendarWidget? _calendarWidget;
    private BatteryWidget? _batteryWidget;
    private NotesWidget? _notesWidget;
    private SearchWidget? _searchWidget;
    private SystemMonitorWidget? _sysMonWidget;

    static App()
    {
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, SingleInstanceMutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            Shutdown(0);
            return;
        }

        _settings = new SettingsService();
        Loc.SetLanguage(_settings.Current.Language);
        ThemePalette.Apply(_settings.Current.ColorScheme);

        // Show enabled widget windows IMMEDIATELY on startup; start heavy I/O services asynchronously.
        SyncActiveWidgetsAndServices();

        _tray = new TrayIconService(_settings.Current.LockWidgets, StartupService.IsEnabled());
        _tray.ToggleLockRequested += OnToggleLock;
        _tray.ResetPositionsRequested += OnResetPositions;
        _tray.OpenSettingsRequested += OnOpenSettings;
        _tray.ToggleStartupRequested += OnToggleStartup;
        _tray.ExitRequested += OnExitRequested;

        if (Array.Exists(e.Args, a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
        {
            Dispatcher.BeginInvoke(OnOpenSettings, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    private IEnumerable<WidgetWindowBase> ActiveWidgets
    {
        get
        {
            if (_clockWidget is not null) yield return _clockWidget;
            if (_mediaWidget is not null) yield return _mediaWidget;
            if (_calendarWidget is not null) yield return _calendarWidget;
            if (_batteryWidget is not null) yield return _batteryWidget;
            if (_notesWidget is not null) yield return _notesWidget;
            if (_searchWidget is not null) yield return _searchWidget;
            if (_sysMonWidget is not null) yield return _sysMonWidget;
        }
    }

    private void SyncActiveWidgetsAndServices()
    {
        if (_settings is null) return;
        var cur = _settings.Current;

        // 1. Clock
        if (cur.ShowClockWidget)
        {
            if (_clockWidget is null)
            {
                _clockService = new ClockService();
                _clockWidget = new ClockWidget(_settings, _clockService);
                _clockWidget.Show();
                _clockService.Start();
            }
        }
        else if (_clockWidget is not null)
        {
            _clockWidget.Close(); _clockWidget = null;
            _clockService?.Dispose(); _clockService = null;
        }

        // 2. Media (SMTC async init)
        if (cur.ShowMediaWidget)
        {
            if (_mediaWidget is null)
            {
                _mediaService = new MediaService(Dispatcher);
                _mediaWidget = new MediaWidget(_settings, _mediaService);
                _mediaWidget.Show();
                _ = Task.Run(() => _mediaService.StartAsync());
            }
            _mediaWidget.RefreshAutoHideState(immediateWhenHiding: true);
        }
        else if (_mediaWidget is not null)
        {
            _mediaWidget.Close(); _mediaWidget = null;
            _mediaService?.Dispose(); _mediaService = null;
        }

        // 3. Google Calendar (async init)
        if (cur.ShowCalendarWidget)
        {
            if (_calendarWidget is null)
            {
                _calendarService = new GoogleCalendarService(_settings, Dispatcher);
                _calendarWidget = new CalendarWidget(_settings, _calendarService);
                _calendarWidget.Show();
                _ = Task.Run(() => _calendarService.StartAsync());
            }
        }
        else if (_calendarWidget is not null)
        {
            _calendarWidget.Close(); _calendarWidget = null;
            _calendarService?.Dispose(); _calendarService = null;
        }

        // 4. Battery Monitor (async HID/BT scan)
        if (cur.ShowBatteryWidget)
        {
            if (_batteryWidget is null)
            {
                _batteryService = new BatteryMonitorService(_settings, Dispatcher);
                _batteryService.LowBatteryAlert += OnLowBatteryAlert;
                _batteryWidget = new BatteryWidget(_settings, _batteryService);
                _batteryWidget.Show();
                _batteryService.Start();
            }
        }
        else if (_batteryWidget is not null)
        {
            if (_batteryService is not null) _batteryService.LowBatteryAlert -= OnLowBatteryAlert;
            _batteryWidget.Close(); _batteryWidget = null;
            _batteryService?.Dispose(); _batteryService = null;
        }

        // 5. Quick Notes
        if (cur.ShowNotesWidget)
        {
            if (_notesWidget is null)
            {
                _notesWidget = new NotesWidget(_settings);
                _notesWidget.Show();
            }
        }
        else if (_notesWidget is not null)
        {
            _notesWidget.Close(); _notesWidget = null;
        }

        // 6. Web Search
        if (cur.ShowSearchWidget)
        {
            if (_searchWidget is null)
            {
                _searchWidget = new SearchWidget(_settings);
                _searchWidget.Show();
            }
            _searchWidget.SetEngine(cur.SearchEngine);
        }
        else if (_searchWidget is not null)
        {
            _searchWidget.Close(); _searchWidget = null;
        }

        // 7. System Monitor
        if (cur.ShowSystemMonitorWidget)
        {
            if (_sysMonWidget is null)
            {
                _sysMonService = new SystemMonitorService(Dispatcher);
                _sysMonWidget = new SystemMonitorWidget(_settings, _sysMonService);
                _sysMonWidget.Show();
                _sysMonService.Start();
            }
        }
        else if (_sysMonWidget is not null)
        {
            _sysMonWidget.Close(); _sysMonWidget = null;
            _sysMonService?.Dispose(); _sysMonService = null;
        }
    }

    private void OnLowBatteryAlert(string deviceName, int percent)
    {
        _tray?.ShowBalloonNotification(Loc.BatteryLowTitle, string.Format(Loc.BatteryLowBody, deviceName, percent));
    }

    private void ApplyThemePreview(string colorScheme, string backgroundStyle, int opacity, string corner, string? clockStyleOverride = null)
    {
        ThemePalette.Apply(colorScheme);
        EnsureWidgetWindowModes(colorScheme, backgroundStyle, opacity, corner, clockStyleOverride ?? _settings?.Current.ClockStyle ?? "digital");
        foreach (var w in ActiveWidgets)
        {
            w.ApplyThemeAndCorners(colorScheme, backgroundStyle, opacity, corner);
        }
    }

    /// <summary>
    /// Transparent mode (and Digital clock) use AllowsTransparency=true for pure zero-DWM floating pixels,
    /// while Acrylic/Solid/HighContrast cards (and Analog card dial) use AllowsTransparency=false + WindowChrome.
    /// Recreates only widgets whose window transparency mode changed.
    /// </summary>
    private void EnsureWidgetWindowModes(string colorScheme, string backgroundStyle, int opacity, string corner, string clockStyle)
    {
        if (_settings is null) return;
        bool wantCardLayered = string.Equals(AcrylicHelper.NormalizeStyle(backgroundStyle), "transparent", StringComparison.OrdinalIgnoreCase);
        bool wantClockLayered = !ClockWidget.NeedsAnalogCardSurface(clockStyle, backgroundStyle);

        bool needClock = _clockWidget is not null && _clockWidget.UsesLayeredTransparency != wantClockLayered;
        bool needMedia = _mediaWidget is not null && _mediaWidget.UsesLayeredTransparency != wantCardLayered;
        bool needCal = _calendarWidget is not null && _calendarWidget.UsesLayeredTransparency != wantCardLayered;
        bool needBatt = _batteryWidget is not null && _batteryWidget.UsesLayeredTransparency != wantCardLayered;
        bool needNotes = _notesWidget is not null && _notesWidget.UsesLayeredTransparency != wantCardLayered;
        bool needSearch = _searchWidget is not null && _searchWidget.UsesLayeredTransparency != wantCardLayered;
        bool needSysMon = _sysMonWidget is not null && _sysMonWidget.UsesLayeredTransparency != wantCardLayered;

        if (!needClock && !needMedia && !needCal && !needBatt && !needNotes && !needSearch && !needSysMon) return;

        var cur = _settings.Current;
        string savedScheme = cur.ColorScheme;
        string savedStyle = cur.BackgroundStyle;
        int savedOpacity = cur.GlassOpacityPercent;
        string savedCorner = cur.CornerStyle;
        string savedClockStyle = cur.ClockStyle;
        try
        {
            cur.ColorScheme = colorScheme;
            cur.BackgroundStyle = backgroundStyle;
            cur.GlassOpacityPercent = opacity;
            cur.CornerStyle = corner;
            cur.ClockStyle = clockStyle;

            // Pass 1: Clear and close ALL outdated windows in one instant pass so no white card
            // (e.g. Notes or Search at the end of the list) lingers on screen during recreation.
            if (needClock) { _clockWidget!.ClearSurfaceImmediately(); _clockWidget.Close(); _clockWidget = null; }
            if (needMedia) { _mediaWidget!.ClearSurfaceImmediately(); _mediaWidget.Close(); _mediaWidget = null; }
            if (needCal) { _calendarWidget!.ClearSurfaceImmediately(); _calendarWidget.Close(); _calendarWidget = null; }
            if (needBatt) { _batteryWidget!.ClearSurfaceImmediately(); _batteryWidget.Close(); _batteryWidget = null; }
            if (needNotes) { _notesWidget!.ClearSurfaceImmediately(); _notesWidget.Close(); _notesWidget = null; }
            if (needSearch) { _searchWidget!.ClearSurfaceImmediately(); _searchWidget.Close(); _searchWidget = null; }
            if (needSysMon) { _sysMonWidget!.ClearSurfaceImmediately(); _sysMonWidget.Close(); _sysMonWidget = null; }

            // Pass 2: Instantiate and show replacement windows together.
            if (needClock && _clockService is not null)
            {
                _clockWidget = new ClockWidget(_settings, _clockService);
                _clockWidget.Show();
            }
            if (needMedia && _mediaService is not null)
            {
                _mediaWidget = new MediaWidget(_settings, _mediaService);
                _mediaWidget.Show();
                _mediaWidget.RefreshAutoHideState(immediateWhenHiding: true);
            }
            if (needCal && _calendarService is not null)
            {
                _calendarWidget = new CalendarWidget(_settings, _calendarService);
                _calendarWidget.Show();
            }
            if (needBatt && _batteryService is not null)
            {
                _batteryWidget = new BatteryWidget(_settings, _batteryService);
                _batteryWidget.Show();
            }
            if (needNotes)
            {
                _notesWidget = new NotesWidget(_settings);
                _notesWidget.Show();
            }
            if (needSearch)
            {
                _searchWidget = new SearchWidget(_settings);
                _searchWidget.SetEngine(cur.SearchEngine);
                _searchWidget.Show();
            }
            if (needSysMon && _sysMonService is not null)
            {
                _sysMonWidget = new SystemMonitorWidget(_settings, _sysMonService);
                _sysMonWidget.Show();
            }
        }
        finally
        {
            cur.ColorScheme = savedScheme;
            cur.BackgroundStyle = savedStyle;
            cur.GlassOpacityPercent = savedOpacity;
            cur.CornerStyle = savedCorner;
            cur.ClockStyle = savedClockStyle;
        }
    }

    private void ApplyClockPreview(string style, bool use24h, bool showSec, string font, string colorHex, int scale, string scheme, string bgStyle, int opacity)
    {
        EnsureWidgetWindowModes(scheme, bgStyle, opacity, _settings?.Current.CornerStyle ?? "standard", style);
        _clockWidget?.ApplyClockConfig(style, use24h, showSec, font, colorHex, scale, scheme, bgStyle, opacity);
    }

    private void ApplyAllLocalizations()
    {
        _clockWidget?.RefreshLocalization();
        _mediaWidget?.ApplyLocalization();
        _calendarWidget?.ApplyLocalization();
        _batteryWidget?.ApplyLocalization();
        _notesWidget?.ApplyLocalization();
        _searchWidget?.ApplyLocalization();
        _sysMonWidget?.ApplyLocalization();
    }

    private void OnToggleLock()
    {
        if (_settings is null || _tray is null) return;
        _settings.Current.LockWidgets = !_settings.Current.LockWidgets;
        _settings.Save();
        _tray.UpdateState(_settings.Current.LockWidgets, StartupService.IsEnabled());
        Dispatcher.Invoke(() => _mediaWidget?.RefreshAutoHideState(immediateWhenHiding: true));
    }

    private void OnResetPositions()
    {
        if (_settings is null) return;
        _settings.ClearPositions();
        Dispatcher.Invoke(() =>
        {
            var widgets = new List<WidgetWindowBase>(ActiveWidgets);
            foreach (var w in widgets)
            {
                w.ApplyDefaultSize();
                w.ApplyDefaultPosition();
            }
            foreach (var w in widgets)
            {
                w.ResolveInitialPlacement();
                w.SaveCurrentPositionIfMovable();
            }
        });
    }

    private void OnOpenSettings()
    {
        if (_settings is null || _tray is null) return;

        Dispatcher.Invoke(() =>
        {
            if (_settingsWindow is { IsVisible: true })
            {
                _settingsWindow.Activate();
                return;
            }

            var calendars = _calendarService?.Current.Calendars ?? new List<Models.CalendarListEntryInfo>();
            _settingsWindow = new SettingsWindow(
                _settings,
                calendars,
                onPreviewLanguage: ApplyAllLocalizations,
                onPreviewTheme: ApplyThemePreview,
                onPreviewClock: ApplyClockPreview,
                onSettingsApplied: calendarsChanged =>
                {
                    SyncActiveWidgetsAndServices();
                    ApplyThemePreview(_settings.Current.ColorScheme, _settings.Current.BackgroundStyle, _settings.Current.GlassOpacityPercent, _settings.Current.CornerStyle, _settings.Current.ClockStyle);
                    ApplyAllLocalizations();
                    ApplyClockPreview(
                        _settings.Current.ClockStyle,
                        _settings.Current.Clock24Hour,
                        _settings.Current.ClockShowSeconds,
                        _settings.Current.ClockFontPreset,
                        _settings.Current.ClockColorHex,
                        _settings.Current.ClockScalePercent,
                        _settings.Current.ColorScheme,
                        _settings.Current.BackgroundStyle,
                        _settings.Current.GlassOpacityPercent);
                    _mediaWidget?.RefreshProgressBarVisibility();
                    _batteryWidget?.RefreshFilter();
                    _calendarService?.UpdateRefreshInterval();
                    _tray.UpdateState(_settings.Current.LockWidgets, StartupService.IsEnabled());
                    if (calendarsChanged && _calendarService is not null)
                    {
                        _ = _calendarService.RefreshAsync(interactiveAuth: false);
                    }
                },
                onResetPositions: OnResetPositions);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
            _settingsWindow.Activate();
        });
    }

    private void OnToggleStartup()
    {
        if (_settings is null || _tray is null) return;
        StartupService.SetEnabled(!StartupService.IsEnabled());
        _tray.UpdateState(_settings.Current.LockWidgets, StartupService.IsEnabled());
    }

    private void OnExitRequested() => Shutdown(0);

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose(); _tray = null;

        _clockService?.Dispose(); _clockService = null;
        _mediaService?.Dispose(); _mediaService = null;
        _calendarService?.Dispose(); _calendarService = null;
        _batteryService?.Dispose(); _batteryService = null;
        _sysMonService?.Dispose(); _sysMonService = null;

        _clockWidget?.Close();
        _mediaWidget?.Close();
        _calendarWidget?.Close();
        _batteryWidget?.Close();
        _notesWidget?.Close();
        _searchWidget?.Close();
        _sysMonWidget?.Close();

        if (_mutex is not null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            _mutex.Dispose();
            _mutex = null;
        }

        base.OnExit(e);
    }
}

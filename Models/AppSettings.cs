using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace DesktopWidgets.Models;

public sealed class WidgetPosition
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
}

public sealed class AppSettings
{
    public string Language { get; set; } = "auto"; // "auto", "en", "ru"

    // Color scheme: "dark" (default) or "light"
    public string ColorScheme { get; set; } = "dark";
    // Background style: "acrylic", "solid", "highcontrast", "transparent"
    public string BackgroundStyle { get; set; } = "acrylic";

    // Legacy v1.0-pre property kept strictly for seamless migration from older settings.json.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Theme { get; set; }

    // 3 native DWM corner modes: "standard", "small", "sharp"
    public string CornerStyle { get; set; } = "standard";

    // Active widgets (Notes defaults on, Search & System Monitor default off)
    public bool ShowClockWidget { get; set; } = true;
    public bool ShowMediaWidget { get; set; } = true;
    public bool ShowCalendarWidget { get; set; } = true;
    public bool ShowBatteryWidget { get; set; } = true;
    public bool ShowNotesWidget { get; set; } = true;
    public bool ShowSearchWidget { get; set; } = false;
    public bool ShowSystemMonitorWidget { get; set; } = false;

    // Clock options
    public string ClockStyle { get; set; } = "digital"; // "digital", "analog"
    public bool Clock24Hour { get; set; } = true;
    public bool ClockShowSeconds { get; set; } = false;
    public bool ClockAllowMove { get; set; } = false;
    public string ClockFontPreset { get; set; } = "dosis"; // "dosis", "segoe", "custom", or "system:<Name>"
    public string ClockColorHex { get; set; } = "#D2D7E0";
    public int ClockScalePercent { get; set; } = 100;

    // Layout & Glass
    public bool LockWidgets { get; set; } = false;
    public bool SnapToGrid { get; set; } = true;
    public int GridSize { get; set; } = 16;
    public int GlassOpacityPercent { get; set; } = 18;

    // Media
    public bool ShowMediaProgressBar { get; set; } = true;
    public bool AutoHideMediaWhenIdle { get; set; } = true;

    // Battery & Low Battery Notifications
    public bool HideDisconnectedDevices { get; set; } = false;
    public bool DualSenseFullBtReports { get; set; } = true;
    public bool LowBatteryNotifications { get; set; } = true;
    public int LowBatteryThreshold { get; set; } = 20; // 15 or 20

    // Calendar
    public int CalendarRefreshMinutes { get; set; } = 5;
    public List<string> SelectedCalendarIds { get; set; } = new();

    // Search widget
    public string SearchEngine { get; set; } = "google"; // "google", "yandex", "duckduckgo", "bing", "perplexity"

    public Dictionary<string, WidgetPosition> Positions { get; set; } = new();
}

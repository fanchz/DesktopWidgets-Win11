using System;
using System.IO;
using System.Text.Json;
using DesktopWidgets.Models;

namespace DesktopWidgets.Infrastructure;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();

    public string DataDirectory { get; }
    public string SettingsPath { get; }
    public AppSettings Current { get; private set; }

    public SettingsService()
    {
        DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopWidgets");
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        Current = LoadInternal();
    }

    private AppSettings LoadInternal()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Positions ??= new();
                    loaded.SelectedCalendarIds ??= new();
                    loaded.Language = string.IsNullOrWhiteSpace(loaded.Language) ? "auto" : loaded.Language;

                    // Seamless backward compatibility with legacy single "Theme" setting.
                    if (!string.IsNullOrWhiteSpace(loaded.Theme))
                    {
                        switch (loaded.Theme.Trim().ToLowerInvariant())
                        {
                            case "darkgray":
                                loaded.ColorScheme = "dark";
                                loaded.BackgroundStyle = "solid";
                                break;
                            case "oled":
                                loaded.ColorScheme = "dark";
                                loaded.BackgroundStyle = "highcontrast";
                                break;
                            case "transparent":
                                loaded.BackgroundStyle = "transparent";
                                break;
                            default:
                                loaded.BackgroundStyle = "acrylic";
                                break;
                        }
                        loaded.Theme = null;
                    }

                    loaded.ColorScheme = AcrylicHelper.NormalizeScheme(loaded.ColorScheme);
                    loaded.BackgroundStyle = AcrylicHelper.NormalizeStyle(loaded.BackgroundStyle);
                    loaded.CornerStyle = string.IsNullOrWhiteSpace(loaded.CornerStyle) ? "standard" : loaded.CornerStyle;
                    loaded.ClockStyle = string.IsNullOrWhiteSpace(loaded.ClockStyle) ? "digital" : loaded.ClockStyle;
                    loaded.ClockFontPreset = NormalizeClockFontPreset(loaded.ClockFontPreset);
                    loaded.ClockColorHex = string.IsNullOrWhiteSpace(loaded.ClockColorHex)
                        ? AcrylicHelper.DefaultClockColor(loaded.ColorScheme)
                        : loaded.ClockColorHex;
                    loaded.ClockScalePercent = Math.Clamp(loaded.ClockScalePercent, 70, 130);
                    loaded.LowBatteryThreshold = loaded.LowBatteryThreshold <= 15 ? 15 : 20;
                    loaded.SearchEngine = string.IsNullOrWhiteSpace(loaded.SearchEngine) ? "google" : loaded.SearchEngine;
                    loaded.GridSize = Math.Clamp(loaded.GridSize, 4, 64);
                    loaded.GlassOpacityPercent = Math.Clamp(loaded.GlassOpacityPercent, 4, 75);
                    loaded.CalendarRefreshMinutes = Math.Clamp(loaded.CalendarRefreshMinutes, 1, 60);
                    return loaded;
                }
            }
        }
        catch
        {
            // Keep defaults if JSON is corrupted or unreadable.
        }

        return new AppSettings();
    }

    public static string NormalizeClockFontPreset(string? preset)
    {
        if (string.IsNullOrWhiteSpace(preset)) return "dosis";
        return preset switch
        {
            "dosis" or "segoe" or "custom"
            or "system:Segoe UI"
            or "system:Bahnschrift"
            or "system:Arial Rounded MT Bold"
            or "system:Consolas" => preset,
            _ => "dosis"
        };
    }

    public void Save()
    {
        lock (_lock)
        {
            try
            {
                Current.Theme = null;
                Directory.CreateDirectory(DataDirectory);
                string json = JsonSerializer.Serialize(Current, JsonOptions);
                string tmpPath = SettingsPath + ".tmp";
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, SettingsPath, overwrite: true);
            }
            catch
            {
                // Avoid crashing the background host on transient IO errors.
            }
        }
    }

    public void UpdatePosition(string widgetKey, double left, double top, double? width = null, double? height = null)
    {
        if (!Current.Positions.TryGetValue(widgetKey, out var existing))
        {
            existing = new WidgetPosition();
            Current.Positions[widgetKey] = existing;
        }
        existing.Left = Math.Round(left, 1);
        existing.Top = Math.Round(top, 1);
        if (width.HasValue) existing.Width = Math.Round(width.Value, 1);
        if (height.HasValue) existing.Height = Math.Round(height.Value, 1);
        Save();
    }

    public WidgetPosition? GetPosition(string widgetKey)
        => Current.Positions.TryGetValue(widgetKey, out var pos) ? pos : null;

    public void ClearPositions()
    {
        Current.Positions.Clear();
        Save();
    }
}

namespace DesktopWidgets.Models;

public enum BatteryDeviceKind
{
    Mouse,
    Earbuds,
    Gamepad
}

public sealed record DeviceBatteryInfo(
    string Key,
    string Name,
    BatteryDeviceKind Kind,
    string ConnectionLabel,
    bool IsConnected,
    int? Percent,
    bool IsCharging,
    int? LeftPercent = null,
    int? RightPercent = null,
    int? CasePercent = null,
    string? StatusNote = null,
    bool IsStale = false)
{
    public bool HasEarbudsBreakdown => LeftPercent.HasValue || RightPercent.HasValue || CasePercent.HasValue;

    public string EarbudsBreakdownText
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>(3);
            if (LeftPercent.HasValue) parts.Add($"L {LeftPercent.Value}%");
            if (RightPercent.HasValue) parts.Add($"R {RightPercent.Value}%");
            if (CasePercent.HasValue) parts.Add($"{DesktopWidgets.Infrastructure.Loc.BatteryCase} {CasePercent.Value}%");
            return string.Join(" · ", parts);
        }
    }
}

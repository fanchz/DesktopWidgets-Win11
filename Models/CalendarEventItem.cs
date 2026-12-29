using System;
using System.Collections.Generic;

namespace DesktopWidgets.Models;

public enum CalendarConnectionState
{
    NeedsCredentials,
    NeedsAuth,
    Loading,
    Ready,
    Error
}

public sealed class CalendarListEntryInfo
{
    public string Id { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string BackgroundColor { get; set; } = "#5B9BFF";
    public bool IsPrimary { get; set; }
}

public sealed class CalendarEventItem
{
    public string Id { get; set; } = string.Empty;
    public string CalendarId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public bool IsAllDay { get; set; }
    public string ColorHex { get; set; } = "#5B9BFF";
    public string? HtmlLink { get; set; }
    public string? MeetingUrl { get; set; }
    public string? Location { get; set; }
    public string? Description { get; set; }

    public string TimeRangeText => IsAllDay
        ? DesktopWidgets.Infrastructure.Loc.CalendarAllDay
        : $"{Start:HH:mm}–{End:HH:mm}";
}

public sealed class CalendarDayGroup
{
    public string Header { get; set; } = string.Empty;
    public List<CalendarEventItem> Events { get; set; } = new();
}

public sealed record CalendarSnapshot(
    CalendarConnectionState State,
    List<CalendarDayGroup> Groups,
    List<CalendarListEntryInfo> Calendars,
    string? StatusMessage,
    DateTime? LastUpdated);

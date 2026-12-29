using System;
using System.Windows.Media;

namespace DesktopWidgets.Models;

public sealed record MediaInfo(
    bool HasMedia,
    bool IsPlaying,
    string Title,
    string Artist,
    string SourceName,
    bool IsYandexSource,
    ImageSource? CoverArt,
    bool HasTimeline,
    TimeSpan Position,
    TimeSpan Duration,
    bool CanSeek)
{
    public static MediaInfo Idle { get; } = new(
        HasMedia: false,
        IsPlaying: false,
        Title: string.Empty,
        Artist: string.Empty,
        SourceName: string.Empty,
        IsYandexSource: false,
        CoverArt: null,
        HasTimeline: false,
        Position: TimeSpan.Zero,
        Duration: TimeSpan.Zero,
        CanSeek: false);
}

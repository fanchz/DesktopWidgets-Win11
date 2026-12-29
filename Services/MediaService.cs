using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DesktopWidgets.Services;

public sealed class MediaService : IDisposable
{
    private const int MaxCoverCache = 20;
    // Fast inline wait when track changes (or first track loads) so (text + cover) swap together in ONE atomic Publish.
    // Total worst-case hold is 650 ms so coverless tracks never stall the player.
    private static readonly int[] InlineCoverRetryDelaysMs = { 110, 160, 180, 200 };
    private static readonly int[] BackgroundCoverRetryDelaysMs = { 400, 600, 800 };

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _positionTimer;
    private readonly DispatcherTimer _idleWatchTimer;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    // Lightweight in-memory LRU cache of last 20 decoded covers.
    private readonly Dictionary<string, LinkedListNode<(string Key, ImageSource Image)>> _coverCache = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, ImageSource Image)> _coverLru = new();

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;

    private string _lastTrackKey = string.Empty;
    private ImageSource? _displayedCoverArt;
    private int _coverRetryCount;
    private bool _refreshPending;

    private MediaInfo _current = MediaInfo.Idle;
    private DateTime _lastTimelineSyncUtc = DateTime.UtcNow;
    private bool _disposed;

    public event Action<MediaInfo>? Updated;
    public MediaInfo Current => _current;

    public MediaService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _positionTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _positionTimer.Tick += OnPositionTimerTick;

        _idleWatchTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(2500) };
        _idleWatchTimer.Tick += (_, _) =>
        {
            if (!_disposed && !_current.HasMedia) _ = RefreshAsync();
        };
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed || _manager is null) return;

            _manager.SessionsChanged += OnSessionsChanged;
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            await RefreshAsync();
            if (!_current.HasMedia && !_disposed) _idleWatchTimer.Start();
        }
        catch
        {
            Publish(MediaInfo.Idle);
            if (!_disposed) _idleWatchTimer.Start();
        }
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) => _ = RefreshAsync();
    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) => _ = RefreshAsync();
    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => _ = RefreshAsync();
    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => _ = RefreshAsync();
    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => _ = RefreshAsync();

    private ImageSource? GetCachedCover(string key)
    {
        if (!_coverCache.TryGetValue(key, out var node)) return null;
        _coverLru.Remove(node);
        _coverLru.AddFirst(node);
        return node.Value.Image;
    }

    private void PutCachedCover(string key, ImageSource image)
    {
        if (_coverCache.TryGetValue(key, out var existing))
        {
            _coverLru.Remove(existing);
            existing.Value = (key, image);
            _coverLru.AddFirst(existing);
            return;
        }

        var node = _coverLru.AddFirst((key, image));
        _coverCache[key] = node;

        while (_coverLru.Count > MaxCoverCache && _coverLru.Last is not null)
        {
            string oldestKey = _coverLru.Last.Value.Key;
            _coverLru.RemoveLast();
            _coverCache.Remove(oldestKey);
        }
    }

    private GlobalSystemMediaTransportControlsSession? PickPreferredSession()
    {
        if (_manager is null) return null;
        var sessions = _manager.GetSessions();
        if (sessions is null || sessions.Count == 0) return null;

        var yandexSessions = sessions.Where(s => IsYandexMusic(s.SourceAppUserModelId)).ToList();
        var playingYandex = yandexSessions.FirstOrDefault(s =>
            s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
        if (playingYandex is not null) return playingYandex;

        var anyPlaying = sessions.FirstOrDefault(s =>
            s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
        if (anyPlaying is not null) return anyPlaying;

        if (yandexSessions.Count > 0) return yandexSessions[0];
        return _manager.GetCurrentSession() ?? sessions[0];
    }

    private static bool IsYandexMusic(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        string lower = appId.ToLowerInvariant();
        return lower.Contains("yandex") || lower.Contains("ymusic") || lower.Contains("ya.music") || lower.Contains("яндекс");
    }

    private static string FriendlySourceName(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return Loc.MediaGenericSource;
        if (IsYandexMusic(appId)) return "Яндекс Музыка";

        string lower = appId.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge") || lower.Contains("edge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("telegram")) return "Telegram";
        if (lower.Contains("vlc")) return "VLC";

        string trimmed = appId.Split('!', '\\').LastOrDefault() ?? appId;
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[..^4];
        return trimmed.Length > 18 ? trimmed[..18] : trimmed;
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? next)
    {
        if (ReferenceEquals(_activeSession, next)) return;

        if (_activeSession is not null)
        {
            try
            {
                _activeSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _activeSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                _activeSession.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
            }
            catch { }
        }

        _activeSession = next;
        if (_activeSession is not null)
        {
            try
            {
                _activeSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
                _activeSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
                _activeSession.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
            }
            catch { }
        }
    }

    public async Task RefreshAsync()
    {
        if (_disposed) return;
        if (!await _refreshGate.WaitAsync(0))
        {
            _refreshPending = true;
            return;
        }

        try
        {
            do
            {
                _refreshPending = false;
                await RefreshOnceInternalAsync();
            }
            while (_refreshPending && !_disposed);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RefreshOnceInternalAsync()
    {
        int retryDelayMs = 0;
        string retryTrackKey = string.Empty;

        try
        {
            if (_manager is null)
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if (_manager is not null && !_disposed)
                {
                    _manager.SessionsChanged += OnSessionsChanged;
                    _manager.CurrentSessionChanged += OnCurrentSessionChanged;
                }
            }

            var session = PickPreferredSession();
            AttachSession(session);

            if (session is null)
            {
                _lastTrackKey = string.Empty;
                _displayedCoverArt = null;
                _coverRetryCount = 0;
                Publish(MediaInfo.Idle);
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            if (props is null || (string.IsNullOrWhiteSpace(props.Title) && string.IsNullOrWhiteSpace(props.Artist)))
            {
                _displayedCoverArt = null;
                Publish(MediaInfo.Idle);
                return;
            }

            var playback = session.GetPlaybackInfo();
            bool isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            bool canSeek = playback?.Controls?.IsPlaybackPositionEnabled ?? false;

            var timeline = session.GetTimelineProperties();
            TimeSpan duration = TimeSpan.Zero;
            TimeSpan position = TimeSpan.Zero;
            bool hasTimeline = false;

            if (timeline is not null && timeline.EndTime > timeline.StartTime)
            {
                TimeSpan rawDuration = timeline.EndTime - timeline.StartTime;
                if (rawDuration.TotalSeconds >= 1 && rawDuration.TotalHours < 24)
                {
                    duration = rawDuration;
                    TimeSpan rawPos = timeline.Position - timeline.StartTime;
                    if (rawPos < TimeSpan.Zero) rawPos = TimeSpan.Zero;
                    if (rawPos > duration) rawPos = duration;
                    position = rawPos;
                    hasTimeline = true;
                    _lastTimelineSyncUtc = DateTime.UtcNow;
                }
            }

            string trackKey = $"{session.SourceAppUserModelId}|{props.Title}|{props.Artist}";
            bool isTrackChange = !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);
            if (isTrackChange)
            {
                _lastTrackKey = trackKey;
                _coverRetryCount = 0;
            }

            ImageSource? cached = GetCachedCover(trackKey);
            ImageSource? coverToShow;

            if (cached is not null)
            {
                _displayedCoverArt = cached;
                coverToShow = cached;
                _coverRetryCount = 0;
            }
            else
            {
                // Immediate first read with zero delay.
                var loaded = await LoadCoverArtAsync(props.Thumbnail);

                // If this is a new track (or first track after launch) and cover isn't ready yet,
                // hold the previous (text + cover) pair briefly (max ~650 ms) while re-querying SMTC
                // so track title & album art update together in a single frame.
                if (loaded is null && (isTrackChange || _displayedCoverArt is null))
                {
                    foreach (int delayMs in InlineCoverRetryDelaysMs)
                    {
                        if (_disposed || _refreshPending) break;
                        await Task.Delay(delayMs);
                        if (_disposed || _refreshPending) break;

                        var freshSession = PickPreferredSession();
                        if (freshSession is null) break;
                        var freshProps = await freshSession.TryGetMediaPropertiesAsync();
                        if (freshProps is null) continue;

                        string freshKey = $"{freshSession.SourceAppUserModelId}|{freshProps.Title}|{freshProps.Artist}";
                        if (!string.Equals(freshKey, trackKey, StringComparison.Ordinal))
                        {
                            // User already skipped to another track — abort this stale wait and refresh immediately.
                            _refreshPending = true;
                            return;
                        }

                        loaded = await LoadCoverArtAsync(freshProps.Thumbnail);
                        if (loaded is not null) break;
                    }
                }

                if (loaded is not null)
                {
                    PutCachedCover(trackKey, loaded);
                    _displayedCoverArt = loaded;
                    coverToShow = loaded;
                    _coverRetryCount = 0;
                }
                else if (_coverRetryCount < BackgroundCoverRetryDelaysMs.Length)
                {
                    // Timeout reached (~650 ms) or subsequent retry: publish text now so player stays responsive,
                    // keep previous cover (if any), and continue quiet background retries.
                    retryDelayMs = BackgroundCoverRetryDelaysMs[_coverRetryCount++];
                    retryTrackKey = trackKey;
                    coverToShow = _displayedCoverArt;
                }
                else
                {
                    // Exhausted all retries: show music note placeholder for a genuinely coverless track.
                    _displayedCoverArt = null;
                    coverToShow = null;
                }
            }

            var info = new MediaInfo(
                HasMedia: true,
                IsPlaying: isPlaying,
                Title: props.Title?.Trim() ?? string.Empty,
                Artist: props.Artist?.Trim() ?? string.Empty,
                SourceName: FriendlySourceName(session.SourceAppUserModelId),
                IsYandexSource: IsYandexMusic(session.SourceAppUserModelId),
                CoverArt: coverToShow,
                HasTimeline: hasTimeline,
                Position: position,
                Duration: duration,
                CanSeek: hasTimeline && canSeek);

            Publish(info);
        }
        catch
        {
            // Keep last valid state on transient WinRT COM errors.
        }

        if (retryDelayMs > 0 && !_disposed)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(retryDelayMs);
                if (!_disposed && string.Equals(_lastTrackKey, retryTrackKey, StringComparison.Ordinal) && GetCachedCover(retryTrackKey) is null)
                {
                    await RefreshAsync();
                }
            });
        }
    }

    private static async Task<ImageSource?> LoadCoverArtAsync(IRandomAccessStreamReference? thumbnailRef)
    {
        if (thumbnailRef is null) return null;

        try
        {
            using IRandomAccessStreamWithContentType stream = await thumbnailRef.OpenReadAsync();
            try { stream.Seek(0); } catch { }

            byte[] bytes;
            using (var netStream = stream.AsStreamForRead())
            using (var ms = new MemoryStream())
            {
                await netStream.CopyToAsync(ms);
                bytes = ms.ToArray();
            }

            if (bytes.Length == 0 || bytes.Length > 10 * 1024 * 1024) return null;
            return DecodeBitmap(bytes, decodePixelWidth: 480) ?? DecodeBitmap(bytes, decodePixelWidth: 0);
        }
        catch
        {
            return null;
        }
    }

    private static BitmapImage? DecodeBitmap(byte[] bytes, int decodePixelWidth)
    {
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            if (decodePixelWidth > 0) bmp.DecodePixelWidth = decodePixelWidth;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void OnPositionTimerTick(object? sender, EventArgs e)
    {
        if (!_current.HasMedia || !_current.IsPlaying || !_current.HasTimeline)
        {
            _positionTimer.Stop();
            return;
        }

        var elapsed = DateTime.UtcNow - _lastTimelineSyncUtc;
        _lastTimelineSyncUtc = DateTime.UtcNow;

        TimeSpan nextPos = _current.Position + elapsed;
        if (nextPos > _current.Duration) nextPos = _current.Duration;

        _current = _current with { Position = nextPos };
        Updated?.Invoke(_current);
    }

    private void Publish(MediaInfo info)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _current = info;

            if (info.HasMedia)
            {
                if (_idleWatchTimer.IsEnabled) _idleWatchTimer.Stop();
            }
            else
            {
                if (!_idleWatchTimer.IsEnabled) _idleWatchTimer.Start();
            }

            if (info.HasMedia && info.IsPlaying && info.HasTimeline)
            {
                if (!_positionTimer.IsEnabled) _positionTimer.Start();
            }
            else
            {
                if (_positionTimer.IsEnabled) _positionTimer.Stop();
            }

            Updated?.Invoke(info);
        });
    }

    public async Task PreviousAsync() { if (_activeSession is not null) try { await _activeSession.TrySkipPreviousAsync(); } catch { } }
    public async Task TogglePlayPauseAsync() { if (_activeSession is not null) try { await _activeSession.TryTogglePlayPauseAsync(); } catch { } }
    public async Task NextAsync() { if (_activeSession is not null) try { await _activeSession.TrySkipNextAsync(); } catch { } }

    public async Task<bool> SeekAsync(TimeSpan target)
    {
        if (_activeSession is null || !_current.HasTimeline || !_current.CanSeek) return false;
        try
        {
            var timeline = _activeSession.GetTimelineProperties();
            TimeSpan clamped = target < TimeSpan.Zero ? TimeSpan.Zero : target > _current.Duration ? _current.Duration : target;
            bool ok = await _activeSession.TryChangePlaybackPositionAsync((timeline.StartTime + clamped).Ticks);
            if (ok)
            {
                _lastTimelineSyncUtc = DateTime.UtcNow;
                Publish(_current with { Position = clamped });
            }
            return ok;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _positionTimer.Stop();
        _positionTimer.Tick -= OnPositionTimerTick;
        _idleWatchTimer.Stop();
        AttachSession(null);

        if (_manager is not null)
        {
            _manager.SessionsChanged -= OnSessionsChanged;
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _manager = null;
        }

        _coverCache.Clear();
        _coverLru.Clear();
        _refreshGate.Dispose();
    }
}

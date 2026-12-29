using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using Google.Apis.Util.Store;

namespace DesktopWidgets.Services;

public sealed class GoogleCalendarService : IDisposable
{
    private static readonly string[] Scopes =
    {
        CalendarService.Scope.CalendarEvents,
        CalendarService.Scope.CalendarReadonly
    };

    private static readonly CultureInfo RuCulture = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly Dictionary<string, string> EventColorPalette = new()
    {
        ["1"] = "#7986CB",
        ["2"] = "#33B679",
        ["3"] = "#8E24AA",
        ["4"] = "#E67C73",
        ["5"] = "#F6BF26",
        ["6"] = "#F4511E",
        ["7"] = "#039BE5",
        ["8"] = "#616161",
        ["9"] = "#3F51B5",
        ["10"] = "#0B8043",
        ["11"] = "#D50000"
    };

    private readonly SettingsService _settings;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _refreshTimer;
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    private readonly string _credentialsPath;
    private readonly string _tokenDir;
    private readonly string _cachePath;

    private CalendarService? _apiService;
    private CalendarSnapshot _current;
    private bool _disposed;

    public string CredentialsPath => _credentialsPath;
    public CalendarSnapshot Current => _current;
    public event Action<CalendarSnapshot>? Updated;

    public GoogleCalendarService(SettingsService settings, Dispatcher dispatcher)
    {
        _settings = settings;
        _dispatcher = dispatcher;

        _credentialsPath = Path.Combine(_settings.DataDirectory, "credentials.json");
        _tokenDir = Path.Combine(_settings.DataDirectory, "GoogleCalendarToken");
        _cachePath = Path.Combine(_settings.DataDirectory, "calendar_cache.json");

        _current = new CalendarSnapshot(
            CalendarConnectionState.NeedsCredentials,
            new List<CalendarDayGroup>(),
            new List<CalendarListEntryInfo>(),
            null,
            null);

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMinutes(Math.Clamp(_settings.Current.CalendarRefreshMinutes, 1, 60))
        };
        _refreshTimer.Tick += (_, _) => _ = RefreshAsync();
    }

    public bool HasCredentialsFile()
    {
        if (File.Exists(_credentialsPath)) return true;

        string besideExe = Path.Combine(AppContext.BaseDirectory, "credentials.json");
        return File.Exists(besideExe);
    }

    private string? ResolveCredentialsPath()
    {
        if (File.Exists(_credentialsPath)) return _credentialsPath;

        string besideExe = Path.Combine(AppContext.BaseDirectory, "credentials.json");
        return File.Exists(besideExe) ? besideExe : null;
    }

    public bool ImportCredentialsFile(string sourcePath)
    {
        try
        {
            Directory.CreateDirectory(_settings.DataDirectory);
            File.Copy(sourcePath, _credentialsPath, overwrite: true);
            _apiService = null;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void UpdateRefreshInterval()
    {
        _refreshTimer.Interval = TimeSpan.FromMinutes(Math.Clamp(_settings.Current.CalendarRefreshMinutes, 1, 60));
    }

    public async Task StartAsync()
    {
        LoadCacheIfAvailable();

        if (!HasCredentialsFile())
        {
            Publish(_current with
            {
                State = CalendarConnectionState.NeedsCredentials,
                StatusMessage = "Добавьте credentials.json"
            });
            return;
        }

        // Only auto-refresh silently if a token already exists on disk; otherwise wait for user click.
        if (Directory.Exists(_tokenDir) && Directory.EnumerateFiles(_tokenDir).Any())
        {
            await RefreshAsync(interactiveAuth: false);
        }
        else
        {
            Publish(_current with
            {
                State = CalendarConnectionState.NeedsAuth,
                StatusMessage = "Нажмите для входа в Google"
            });
        }

        _refreshTimer.Start();
    }

    public async Task ConnectAndRefreshAsync()
    {
        if (!HasCredentialsFile())
        {
            Publish(_current with
            {
                State = CalendarConnectionState.NeedsCredentials,
                StatusMessage = "Добавьте credentials.json"
            });
            return;
        }

        await RefreshAsync(interactiveAuth: true);
        if (!_refreshTimer.IsEnabled && _current.State == CalendarConnectionState.Ready)
        {
            _refreshTimer.Start();
        }
    }

    public async Task RefreshAsync(bool interactiveAuth = false)
    {
        if (_disposed) return;
        if (!await _syncGate.WaitAsync(0)) return;

        try
        {
            string? credPath = ResolveCredentialsPath();
            if (credPath is null)
            {
                Publish(_current with
                {
                    State = CalendarConnectionState.NeedsCredentials,
                    StatusMessage = "Добавьте credentials.json"
                });
                return;
            }

            if (_apiService is null)
            {
                bool hasToken = Directory.Exists(_tokenDir) && Directory.EnumerateFiles(_tokenDir).Any();
                if (!hasToken && !interactiveAuth)
                {
                    Publish(_current with
                    {
                        State = CalendarConnectionState.NeedsAuth,
                        StatusMessage = "Требуется вход в Google"
                    });
                    return;
                }

                Publish(_current with
                {
                    State = CalendarConnectionState.Loading,
                    StatusMessage = "Подключение к Google..."
                });

                using var stream = new FileStream(credPath, FileMode.Open, FileAccess.Read);
                var secrets = GoogleClientSecrets.FromStream(stream).Secrets;
                Directory.CreateDirectory(_tokenDir);

                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                    secrets,
                    Scopes,
                    "user",
                    cts.Token,
                    new FileDataStore(_tokenDir, fullPath: true));

                _apiService = new CalendarService(new BaseClientService.Initializer
                {
                    HttpClientInitializer = credential,
                    ApplicationName = "DesktopWidgets"
                });
            }

            // 1. Load all user calendars (including Samsung Calendar / secondary calendars synced to Google).
            var listResponse = await _apiService.CalendarList.List().ExecuteAsync();
            var calendars = (listResponse.Items ?? new List<CalendarListEntry>())
                .Where(c => c.Selected != false || c.Primary == true)
                .OrderByDescending(c => c.Primary == true)
                .ThenBy(c => c.Summary, StringComparer.OrdinalIgnoreCase)
                .Select(c => new CalendarListEntryInfo
                {
                    Id = c.Id ?? "primary",
                    Summary = string.IsNullOrWhiteSpace(c.SummaryOverride) ? (c.Summary ?? "Календарь") : c.SummaryOverride,
                    BackgroundColor = NormalizeHex(c.BackgroundColor, "#5B9BFF"),
                    IsPrimary = c.Primary == true
                })
                .ToList();

            // 2. Determine which calendars to query.
            var selectedIds = _settings.Current.SelectedCalendarIds;
            List<CalendarListEntryInfo> targetCalendars;
            if (selectedIds.Count > 0)
            {
                targetCalendars = calendars.Where(c => selectedIds.Contains(c.Id)).ToList();
                if (targetCalendars.Count == 0)
                    targetCalendars = calendars.Where(c => c.IsPrimary).Take(1).ToList();
            }
            else
            {
                targetCalendars = calendars.Where(c => c.IsPrimary).Take(1).ToList();
                if (targetCalendars.Count == 0 && calendars.Count > 0)
                    targetCalendars = new List<CalendarListEntryInfo> { calendars[0] };

                // Initialize saved selection with primary calendar on first load.
                if (targetCalendars.Count > 0)
                {
                    _settings.Current.SelectedCalendarIds = targetCalendars.Select(c => c.Id).ToList();
                    _settings.Save();
                }
            }

            // 3. Fetch events for the next 7 days from selected calendars.
            DateTime timeMin = DateTime.Today;
            DateTime timeMax = DateTime.Today.AddDays(7);
            var allEvents = new List<CalendarEventItem>();

            foreach (var cal in targetCalendars)
            {
                var req = _apiService.Events.List(cal.Id);
                req.TimeMinDateTimeOffset = new DateTimeOffset(timeMin);
                req.TimeMaxDateTimeOffset = new DateTimeOffset(timeMax);
                req.ShowDeleted = false;
                req.SingleEvents = true;
                req.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;
                req.MaxResults = 40;

                Events events = await req.ExecuteAsync();
                if (events.Items is null) continue;

                foreach (var ev in events.Items)
                {
                    if (ev.Status == "cancelled") continue;

                    bool isAllDay = ev.Start?.DateTimeDateTimeOffset is null && !string.IsNullOrEmpty(ev.Start?.Date);
                    DateTime startLocal;
                    DateTime endLocal;

                    if (isAllDay)
                    {
                        if (!DateTime.TryParse(ev.Start!.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out startLocal))
                            continue;
                        if (ev.End?.Date is null || !DateTime.TryParse(ev.End.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out endLocal))
                            endLocal = startLocal.AddDays(1);
                    }
                    else if (ev.Start?.DateTimeDateTimeOffset is not null)
                    {
                        startLocal = ev.Start.DateTimeDateTimeOffset.Value.LocalDateTime;
                        endLocal = ev.End?.DateTimeDateTimeOffset?.LocalDateTime ?? startLocal.AddHours(1);
                    }
                    else
                    {
                        continue;
                    }

                    // Skip timed events that already ended earlier today.
                    if (!isAllDay && endLocal < DateTime.Now) continue;

                    string color = !string.IsNullOrEmpty(ev.ColorId) && EventColorPalette.TryGetValue(ev.ColorId, out var paletteHex)
                        ? paletteHex
                        : cal.BackgroundColor;

                    allEvents.Add(new CalendarEventItem
                    {
                        Id = ev.Id ?? Guid.NewGuid().ToString("N"),
                        CalendarId = cal.Id,
                        Title = string.IsNullOrWhiteSpace(ev.Summary) ? "(Без названия)" : ev.Summary,
                        Start = startLocal,
                        End = endLocal,
                        IsAllDay = isAllDay,
                        ColorHex = color,
                        HtmlLink = ev.HtmlLink,
                        Location = ev.Location,
                        Description = ev.Description,
                        MeetingUrl = ExtractMeetingUrl(ev.HangoutLink, ev.Location, ev.Description)
                    });
                }
            }

            var groups = BuildGroups(allEvents);
            var snapshot = new CalendarSnapshot(
                CalendarConnectionState.Ready,
                groups,
                calendars,
                null,
                DateTime.Now);

            SaveCache(snapshot);
            Publish(snapshot);
        }
        catch (Exception ex)
        {
            _apiService = null;
            string shortMsg = ex.Message.Contains("access_denied", StringComparison.OrdinalIgnoreCase)
                ? Loc.Pick("Error 403: add your email to Test users (see SETUP_CALENDAR.en.md)", "Ошибка 403: добавьте email в Test users (см. SETUP_CALENDAR.md)")
                : Loc.Pick("Failed to refresh calendar", "Не удалось обновить календарь");

            Publish(_current with
            {
                State = _current.Groups.Count > 0 ? CalendarConnectionState.Ready : CalendarConnectionState.Error,
                StatusMessage = shortMsg
            });
        }
        finally
        {
            _syncGate.Release();
        }
    }

    public async Task<(bool Ok, string? Error)> QuickAddEventAsync(
        string calendarId,
        string title,
        DateTime date,
        TimeSpan startTime,
        TimeSpan endTime,
        bool isAllDay)
    {
        if (_apiService is null)
        {
            await ConnectAndRefreshAsync();
            if (_apiService is null)
                return (false, "Google Календарь не подключён.");
        }

        try
        {
            var newEvent = new Event
            {
                Summary = title.Trim()
            };

            if (isAllDay)
            {
                newEvent.Start = new EventDateTime { Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                newEvent.End = new EventDateTime { Date = date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            }
            else
            {
                DateTime startLocal = date.Date + startTime;
                DateTime endLocal = date.Date + endTime;
                if (endLocal <= startLocal) endLocal = startLocal.AddHours(1);

                newEvent.Start = new EventDateTime
                {
                    DateTimeDateTimeOffset = new DateTimeOffset(startLocal)
                };
                newEvent.End = new EventDateTime
                {
                    DateTimeDateTimeOffset = new DateTimeOffset(endLocal)
                };
            }

            await _apiService.Events.Insert(newEvent, string.IsNullOrWhiteSpace(calendarId) ? "primary" : calendarId).ExecuteAsync();
            await RefreshAsync(interactiveAuth: false);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool Ok, string? Error)> UpdateEventAsync(
        string calendarId,
        string eventId,
        string title,
        DateTime date,
        TimeSpan startTime,
        TimeSpan endTime,
        bool isAllDay)
    {
        if (_apiService is null)
            return (false, Loc.Pick("Google Calendar is not connected.", "Google Календарь не подключён."));

        try
        {
            var calId = string.IsNullOrWhiteSpace(calendarId) ? "primary" : calendarId;
            var existing = await _apiService.Events.Get(calId, eventId).ExecuteAsync();
            existing.Summary = title.Trim();

            if (isAllDay)
            {
                existing.Start = new EventDateTime { Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                existing.End = new EventDateTime { Date = date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            }
            else
            {
                DateTime startLocal = date.Date + startTime;
                DateTime endLocal = date.Date + endTime;
                if (endLocal <= startLocal) endLocal = startLocal.AddHours(1);
                existing.Start = new EventDateTime { DateTimeDateTimeOffset = new DateTimeOffset(startLocal) };
                existing.End = new EventDateTime { DateTimeDateTimeOffset = new DateTimeOffset(endLocal) };
            }

            await _apiService.Events.Update(existing, calId, eventId).ExecuteAsync();
            await RefreshAsync(interactiveAuth: false);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool Ok, string? Error)> DeleteEventAsync(string calendarId, string eventId)
    {
        if (_apiService is null)
            return (false, Loc.Pick("Google Calendar is not connected.", "Google Календарь не подключён."));

        try
        {
            var calId = string.IsNullOrWhiteSpace(calendarId) ? "primary" : calendarId;
            await _apiService.Events.Delete(calId, eventId).ExecuteAsync();
            await RefreshAsync(interactiveAuth: false);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static readonly Regex MeetingUrlRegex = new(
        @"https://(?:meet\.google\.com|[\w.-]*zoom\.us|teams\.microsoft\.com|telemost\.yandex\.ru)/[^\s""<>)\]]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string? ExtractMeetingUrl(string? hangoutLink, string? location, string? description)
    {
        if (!string.IsNullOrWhiteSpace(hangoutLink)) return hangoutLink;
        foreach (string? src in new[] { location, description })
        {
            if (string.IsNullOrWhiteSpace(src)) continue;
            var match = MeetingUrlRegex.Match(src);
            if (match.Success) return match.Value;
        }
        return null;
    }

    private static List<CalendarDayGroup> BuildGroups(List<CalendarEventItem> items)
    {
        DateTime today = DateTime.Today;
        DateTime tomorrow = today.AddDays(1);

        return items
            .OrderBy(e => e.Start.Date)
            .ThenByDescending(e => e.IsAllDay)
            .ThenBy(e => e.Start)
            .GroupBy(e => e.Start.Date)
            .Select(g =>
            {
                string header;
                if (g.Key == today) header = Loc.CalendarToday;
                else if (g.Key == tomorrow) header = Loc.CalendarTomorrow;
                else
                {
                    var culture = Loc.DateCulture;
                    if (Loc.IsRussian)
                    {
                        string wd = g.Key.ToString("ddd", culture).TrimEnd('.');
                        string dt = g.Key.ToString("d MMMM", culture);
                        header = $"{char.ToUpper(wd[0], culture)}{wd[1..]}, {dt}";
                    }
                    else
                    {
                        header = g.Key.ToString("ddd, MMM d", culture);
                    }
                }

                return new CalendarDayGroup
                {
                    Header = header,
                    Events = g.ToList()
                };
            })
            .ToList();
    }

    private static string NormalizeHex(string? hex, string fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        string s = hex.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        return s.Length == 7 || s.Length == 9 ? s : fallback;
    }

    private void LoadCacheIfAvailable()
    {
        try
        {
            if (!File.Exists(_cachePath)) return;
            string json = File.ReadAllText(_cachePath);
            var cached = JsonSerializer.Deserialize<CalendarCacheData>(json);
            if (cached is null) return;

            _current = new CalendarSnapshot(
                CalendarConnectionState.Ready,
                cached.Groups ?? new(),
                cached.Calendars ?? new(),
                null,
                cached.LastUpdated);
        }
        catch
        {
            // Ignore unreadable cache.
        }
    }

    private void SaveCache(CalendarSnapshot snapshot)
    {
        try
        {
            Directory.CreateDirectory(_settings.DataDirectory);
            var data = new CalendarCacheData
            {
                Groups = snapshot.Groups,
                Calendars = snapshot.Calendars,
                LastUpdated = snapshot.LastUpdated
            };
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = false }));
        }
        catch
        {
            // Non-fatal.
        }
    }

    private void Publish(CalendarSnapshot snapshot)
    {
        _current = snapshot;
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
            {
                Updated?.Invoke(snapshot);
            }
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _refreshTimer.Stop();
        _syncGate.Dispose();
    }

    private sealed class CalendarCacheData
    {
        public List<CalendarDayGroup>? Groups { get; set; }
        public List<CalendarListEntryInfo>? Calendars { get; set; }
        public DateTime? LastUpdated { get; set; }
    }
}

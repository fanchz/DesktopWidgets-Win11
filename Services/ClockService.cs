using System;
using System.Windows.Threading;
using DesktopWidgets.Infrastructure;
using Microsoft.Win32;

namespace DesktopWidgets.Services;

public sealed record ClockSnapshot(
    string Hours,
    string Minutes,
    string Seconds,
    string AmPm,
    string DateText,
    double HourAngle,
    double MinuteAngle,
    double SecondAngle);

public sealed class ClockService : IDisposable
{
    private readonly DispatcherTimer _timer;
    private ClockSnapshot? _last;
    private bool _tickEverySecond;
    private bool _use24Hour = true;
    private bool _disposed;

    public event Action<ClockSnapshot>? Updated;

    public ClockService()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += OnTick;

        SystemEvents.TimeChanged += OnSystemTimeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public void Configure(bool use24Hour, bool tickEverySecond)
    {
        _use24Hour = use24Hour;
        _tickEverySecond = tickEverySecond;
        PushNow(force: true);
        ScheduleNextTick();
    }

    public ClockSnapshot GetCurrent()
    {
        DateTime now = DateTime.Now;
        var culture = Loc.DateCulture;

        string dateText;
        if (Loc.IsRussian)
        {
            string weekday = now.ToString("ddd", culture).TrimEnd('.').ToLower(culture);
            string date = now.ToString("d MMMM", culture).ToLower(culture);
            dateText = $"{weekday}, {date}";
        }
        else
        {
            dateText = now.ToString("ddd, MMMM d", culture);
        }

        string hours = _use24Hour ? now.ToString("HH") : now.ToString("%h");
        string ampm = _use24Hour ? string.Empty : (now.Hour < 12 ? "AM" : "PM");

        double secAngle = now.Second * 6.0;
        double minAngle = now.Minute * 6.0 + now.Second * 0.1;
        double hrAngle = (now.Hour % 12) * 30.0 + now.Minute * 0.5;

        return new ClockSnapshot(hours, now.ToString("mm"), now.ToString("ss"), ampm, dateText, hrAngle, minAngle, secAngle);
    }

    public void Start()
    {
        PushNow(force: true);
        ScheduleNextTick();
        _timer.Start();
    }

    public void RefreshNow() => PushNow(force: true);

    private void ScheduleNextTick()
    {
        DateTime now = DateTime.Now;
        int ms = _tickEverySecond
            ? (1000 - now.Millisecond + 25)
            : ((60 - now.Second) * 1000 - now.Millisecond + 40);

        if (ms < 50) ms = _tickEverySecond ? 1000 : 60000;
        _timer.Interval = TimeSpan.FromMilliseconds(ms);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        PushNow(force: false);
        ScheduleNextTick();
    }

    private void OnSystemTimeChanged(object? sender, EventArgs e)
    {
        _timer.Dispatcher.BeginInvoke(() =>
        {
            PushNow(force: true);
            ScheduleNextTick();
        });
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _timer.Dispatcher.BeginInvoke(() =>
            {
                PushNow(force: true);
                ScheduleNextTick();
            });
        }
    }

    private void PushNow(bool force)
    {
        var current = GetCurrent();
        if (force || current != _last)
        {
            _last = current;
            Updated?.Invoke(current);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
        SystemEvents.TimeChanged -= OnSystemTimeChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }
}

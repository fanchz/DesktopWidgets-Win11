using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;

namespace DesktopWidgets.Services.Battery;

public sealed class BatteryMonitorService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _pollTimer;
    private readonly SemaphoreSlim _pollGate = new(1, 1);

    private readonly MouseBatteryReader _mouseReader = new();
    private readonly GalaxyBudsReader _budsReader = new();
    private readonly DualSenseReader _dualSenseReader = new();
    private readonly GenericBluetoothBatteryReader _genericBtReader = new();
    private readonly HidBattReader _hidBattReader = new();

    private readonly HashSet<string> _lowBatteryNotified = new(StringComparer.Ordinal);
    private IReadOnlyList<DeviceBatteryInfo> _current = Array.Empty<DeviceBatteryInfo>();
    private bool _disposed;

    public IReadOnlyList<DeviceBatteryInfo> Current => _current;
    public event Action<IReadOnlyList<DeviceBatteryInfo>>? Updated;
    public event Action<string, int>? LowBatteryAlert;

    public BatteryMonitorService(SettingsService settings, Dispatcher dispatcher)
    {
        _settings = settings;
        _dispatcher = dispatcher;

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(45)
        };
        _pollTimer.Tick += (_, _) => _ = RefreshAsync();
    }

    public void Start()
    {
        _ = RefreshAsync();
        _pollTimer.Start();
    }

    public async Task RefreshAsync()
    {
        if (_disposed) return;
        if (!await _pollGate.WaitAsync(0)) return;

        try
        {
            bool allowFullBt = _settings.Current.DualSenseFullBtReports;
            var results = await Task.Run(() =>
            {
                var list = new List<DeviceBatteryInfo>(6);

                var mouse = _mouseReader.Read();
                if (mouse is not null) list.Add(mouse);

                var buds = _budsReader.Read();
                if (buds is not null) list.Add(buds);

                var pad = _dualSenseReader.Read(allowFullBt);
                if (pad is not null) list.Add(pad);

                var claimedNames = list.Select(d => d.Name).ToList();
                list.AddRange(_genericBtReader.ReadAll(claimedNames));
                list.AddRange(_hidBattReader.ReadExternalBatteries());

                return list;
            });

            if (_disposed) return;
            CheckLowBatteryAlerts(results);

            await _dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                _current = results;
                Updated?.Invoke(results);
            });
        }
        catch { }
        finally
        {
            _pollGate.Release();
        }
    }

    private void CheckLowBatteryAlerts(List<DeviceBatteryInfo> devices)
    {
        if (!_settings.Current.LowBatteryNotifications) return;
        int threshold = _settings.Current.LowBatteryThreshold <= 15 ? 15 : 20;

        foreach (var d in devices)
        {
            if (!d.IsConnected || !d.Percent.HasValue) continue;
            int pct = d.Percent.Value;

            if (d.IsCharging || pct >= threshold + 5)
            {
                _lowBatteryNotified.Remove(d.Key);
                continue;
            }

            if (pct <= threshold && _lowBatteryNotified.Add(d.Key))
            {
                _dispatcher.BeginInvoke(() => LowBatteryAlert?.Invoke(d.Name, pct));
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pollTimer.Stop();
        _pollGate.Dispose();
    }
}

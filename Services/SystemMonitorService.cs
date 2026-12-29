using System;
using System.Windows.Threading;
using DesktopWidgets.Infrastructure;

namespace DesktopWidgets.Services;

public sealed record SystemStatsSnapshot(double CpuPercent, double RamUsedGb, double RamTotalGb, double RamPercent);

/// <summary>
/// Ultra-lightweight CPU & RAM monitor using pure Win32 GetSystemTimes and GlobalMemoryStatusEx.
/// Zero PerformanceCounter, zero admin rights, zero temperature polling (~0% CPU overhead).
/// </summary>
public sealed class SystemMonitorService : IDisposable
{
    private readonly DispatcherTimer _timer;
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasBaseline;
    private bool _disposed;

    public SystemStatsSnapshot Current { get; private set; } = new(0, 0, 0, 0);
    public event Action<SystemStatsSnapshot>? Updated;

    public SystemMonitorService(Dispatcher dispatcher)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _timer.Tick += (_, _) => Sample();
    }

    public void Start()
    {
        Sample();
        _timer.Start();
    }

    private void Sample()
    {
        double cpuPct = ReadCpuPercent();
        var (usedGb, totalGb, ramPct) = ReadMemory();
        Current = new SystemStatsSnapshot(cpuPct, usedGb, totalGb, ramPct);
        Updated?.Invoke(Current);
    }

    private double ReadCpuPercent()
    {
        if (!Win32Interop.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return 0;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasBaseline)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasBaseline = true;
            return 0;
        }

        ulong idleDiff = idle - _prevIdle;
        ulong totalDiff = (kernel - _prevKernel) + (user - _prevUser);

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        if (totalDiff == 0) return 0;
        double busy = totalDiff > idleDiff ? (totalDiff - idleDiff) : 0;
        return Math.Clamp(busy * 100.0 / totalDiff, 0, 100);
    }

    private static (double UsedGb, double TotalGb, double Percent) ReadMemory()
    {
        var mem = new Win32Interop.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32Interop.MEMORYSTATUSEX>() };
        if (!Win32Interop.GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0)
            return (0, 0, 0);

        double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
        double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
        double pct = Math.Clamp(usedGb * 100.0 / totalGb, 0, 100);
        return (usedGb, totalGb, pct);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
    }
}

using System;
using System.Linq;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;

namespace DesktopWidgets.Services.Battery;

/// <summary>
/// Port of Wireless-Device-Battery-Monitor-3.1 requested.rs (realtek_8k) for Darmoshark M3 V2
/// on its Realtek 2.4 GHz receiver (VID 0x0BDA, PID 0xFFE0, UsagePage 0xFFC1, Usage 0x0001).
/// </summary>
public sealed class MouseBatteryReader
{
    private const ushort VendorId = 0x0BDA;
    private const ushort ProductId = 0xFFE0;
    private const ushort UsagePage = 0xFFC1;
    private const ushort Usage = 0x0001;
    private const string DeviceKey = "mouse:darmoshark_m3v2";
    private const string DeviceName = "Darmoshark M3 V2";
    private static readonly TimeSpan GracePeriod = TimeSpan.FromMinutes(30);

    private static readonly byte[][] Queries =
    {
        new byte[] { 0xB3, 0x05 },
        new byte[] { 0xB3, 0x06 },
        new byte[] { 0xB5, 0x05 }
    };

    private (int Percent, bool Charging, DateTime At)? _lastGood;

    public DeviceBatteryInfo? Read()
    {
        var colls = HidInterop.EnumerateByVendor(VendorId, ProductId);
        var target = colls.FirstOrDefault(c =>
            c.UsagePage == UsagePage &&
            c.Usage == Usage &&
            c.InputReportLength >= 64 &&
            c.OutputReportLength >= 64);

        // Return null when receiver is not plugged in (no ghost rows for other users).
        if (target is null)
            return null;

        var reading = QueryReceiver(target);
        if (reading.HasValue)
        {
            _lastGood = (reading.Value.Percent, reading.Value.Charging, DateTime.UtcNow);
            return new DeviceBatteryInfo(
                DeviceKey, DeviceName, BatteryDeviceKind.Mouse, "2.4 ГГц",
                IsConnected: true,
                Percent: reading.Value.Percent,
                IsCharging: reading.Value.Charging);
        }

        // Mouse may be asleep while the 2.4 GHz receiver stays plugged in.
        if (_lastGood.HasValue && DateTime.UtcNow - _lastGood.Value.At < GracePeriod)
        {
            return new DeviceBatteryInfo(
                DeviceKey, DeviceName, BatteryDeviceKind.Mouse, "2.4 ГГц",
                IsConnected: true,
                Percent: _lastGood.Value.Percent,
                IsCharging: _lastGood.Value.Charging,
                StatusNote: Loc.BatteryAsleep,
                IsStale: true);
        }

        return new DeviceBatteryInfo(
            DeviceKey, DeviceName, BatteryDeviceKind.Mouse, "2.4 ГГц",
            IsConnected: false, Percent: null, IsCharging: false, StatusNote: Loc.BatteryAsleepOrOffline);
    }

    private static (int Percent, bool Charging)? QueryReceiver(HidCollectionInfo coll)
    {
        try
        {
            using var handle = HidInterop.OpenReadWriteOverlapped(coll.DevicePath);
            if (handle.IsInvalid) return null;

            foreach (byte[] q in Queries)
            {
                HidInterop.FlushInput(handle);

                int outLen = Math.Max(64, (int)coll.OutputReportLength);
                byte[] request = new byte[outLen];
                // When Windows includes a leading Report ID byte (len == 65), keep byte 0 as 0x00.
                int offset = outLen >= 65 ? 1 : 0;
                Array.Copy(q, 0, request, offset, q.Length);

                if (!HidInterop.WriteOverlapped(handle, request, timeoutMs: 250))
                    continue;

                var deadline = DateTime.UtcNow.AddMilliseconds(500);
                while (DateTime.UtcNow < deadline)
                {
                    int remain = (int)Math.Max(20, (deadline - DateTime.UtcNow).TotalMilliseconds);
                    byte[]? reply = HidInterop.ReadOverlapped(handle, coll.InputReportLength, Math.Min(remain, 120));
                    if (reply is null) continue;

                    var parsed = ParseRealtekLevel(reply);
                    if (parsed.HasValue) return parsed;
                }
            }
        }
        catch
        {
            // Ignore transient HID errors.
        }
        return null;
    }

    private static (int Percent, bool Charging)? ParseRealtekLevel(byte[] raw)
    {
        // Strip leading Report ID 0x00 if present (65-byte Windows HID buffer).
        int offset = (raw.Length >= 65 && raw[0] == 0x00) ? 1 : 0;
        if (raw.Length - offset <= 20) return null;

        byte b0 = raw[offset];
        byte b1 = raw[offset + 1];
        if ((b0 != 0xB4 && b0 != 0xB6) || (b1 != 0x05 && b1 != 0x06)) return null;

        byte val = raw[offset + 20];
        int pct = val & 0x7F;
        if (pct < 1 || pct > 100) return null;

        bool charging = (val & 0x80) != 0;
        return (pct, charging);
    }
}

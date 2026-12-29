using System;
using System.Linq;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;

namespace DesktopWidgets.Services.Battery;

/// <summary>
/// Port of Wireless-Device-Battery-Monitor-3.1 playstation.rs for Sony DualSense / DualSense Edge
/// (VID 0x054C, PID 0x0CE6 / 0x0DF2, UsagePage 0x01, Usage 0x05) over Bluetooth or USB.
/// </summary>
public sealed class DualSenseReader
{
    private const ushort VendorId = 0x054C;
    private static readonly ushort[] ProductIds = { 0x0CE6, 0x0DF2 };
    private const ushort UsagePage = 0x01;
    private const ushort Usage = 0x05;
    private const string DeviceKey = "gamepad:dualsense";
    private const string DeviceName = "Sony DualSense";

    public DeviceBatteryInfo? Read(bool allowFullBluetoothReports)
    {
        var colls = HidInterop.EnumerateByVendor(VendorId, ProductIds);
        var target = colls.FirstOrDefault(c => c.UsagePage == UsagePage && c.Usage == Usage);

        if (target is null)
            return null;

        bool isBluetooth = target.InputReportLength > 64;
        string via = isBluetooth ? "Bluetooth" : "USB";
        string name = target.ProductId == 0x0DF2 ? "DualSense Edge" : DeviceName;

        try
        {
            using var handle = HidInterop.OpenReadWriteOverlapped(target.DevicePath);
            if (handle.IsInvalid)
            {
                return new DeviceBatteryInfo(DeviceKey, name, BatteryDeviceKind.Gamepad, via, true, null, false, StatusNote: Loc.BatteryNoHidAccess);
            }

            if (isBluetooth && allowFullBluetoothReports && target.FeatureReportLength >= 4)
            {
                byte[] feature = new byte[target.FeatureReportLength];
                feature[0] = 0x05; // Calibration feature report switches DualSense BT to full 0x31 report.
                HidInterop.GetFeature(handle, feature);
            }

            bool sawReduced = false;
            var deadline = DateTime.UtcNow.AddMilliseconds(500);
            while (DateTime.UtcNow < deadline)
            {
                int remain = (int)Math.Max(20, (deadline - DateTime.UtcNow).TotalMilliseconds);
                byte[]? report = HidInterop.ReadOverlapped(handle, target.InputReportLength, Math.Min(remain, 120));
                if (report is null || report.Length < 10) continue;

                byte id = report[0];
                if (isBluetooth && id == 0x01)
                {
                    sawReduced = true;
                    if (!allowFullBluetoothReports) break;
                    continue;
                }

                int at = (!isBluetooth && id == 0x01) ? 53 : (id == 0x31 ? 54 : -1);
                if (at < 0 || at >= report.Length) continue;

                byte b = report[at];
                int level = b & 0x0F;
                int state = b >> 4;

                int pct = state == 0x2 ? 100 : Math.Clamp(level * 10 + 5, 0, 100);
                bool charging = state == 0x1 || state == 0x2;

                return new DeviceBatteryInfo(DeviceKey, name, BatteryDeviceKind.Gamepad, via, true, pct, charging);
            }

            if (sawReduced)
            {
                return new DeviceBatteryInfo(DeviceKey, name, BatteryDeviceKind.Gamepad, via, true, null, false, StatusNote: Loc.BatteryBtWaiting);
            }
        }
        catch
        {
            // Ignore transient read error.
        }

        return new DeviceBatteryInfo(DeviceKey, name, BatteryDeviceKind.Gamepad, via, true, null, false, StatusNote: Loc.BatteryNoReply);
    }
}

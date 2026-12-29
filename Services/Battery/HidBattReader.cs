using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DesktopWidgets.Models;
using Microsoft.Win32.SafeHandles;

namespace DesktopWidgets.Services.Battery;

/// <summary>
/// Scans Windows HidBatt / external battery device interfaces (GUID_DEVICE_BATTERY),
/// skipping internal ACPI laptop batteries so external USB HID battery devices appear
/// under their real names automatically.
/// </summary>
public sealed class HidBattReader
{
    private static readonly Guid BatteryClass = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");

    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_BATTERY_QUERY_TAG = 0x00294040;
    private const uint IOCTL_BATTERY_QUERY_INFORMATION = 0x00294044;
    private const uint IOCTL_BATTERY_QUERY_STATUS = 0x0029404C;
    private const uint BATTERY_SYSTEM_BATTERY = 0x80000000;
    private const uint BATTERY_CHARGING = 0x00000004;

    public List<DeviceBatteryInfo> ReadExternalBatteries()
    {
        var results = new List<DeviceBatteryInfo>();
        Guid cls = BatteryClass;
        IntPtr di = SetupDiGetClassDevsW(ref cls, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (di == new IntPtr(-1) || di == IntPtr.Zero) return results;

        try
        {
            var ifd = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            uint idx = 0;

            while (SetupDiEnumDeviceInterfaces(di, IntPtr.Zero, ref cls, idx++, out ifd))
            {
                SetupDiGetDeviceInterfaceDetailW(di, ref ifd, IntPtr.Zero, 0, out uint need, IntPtr.Zero);
                if (need < 8) continue;

                IntPtr detPtr = Marshal.AllocHGlobal((int)need);
                try
                {
                    Marshal.WriteInt32(detPtr, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(di, ref ifd, detPtr, need, out _, IntPtr.Zero))
                        continue;

                    string path = Marshal.PtrToStringUni(detPtr + 4) ?? string.Empty;
                    if (string.IsNullOrEmpty(path)) continue;

                    // Skip internal laptop ACPI batteries.
                    string lower = path.ToLowerInvariant();
                    if (lower.Contains("acpi#") || lower.Contains("pnp0c0a")) continue;

                    var dev = ReadBatteryDevice(path);
                    if (dev is not null) results.Add(dev);
                }
                finally
                {
                    Marshal.FreeHGlobal(detPtr);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(di);
        }

        return results;
    }

    private static DeviceBatteryInfo? ReadBatteryDevice(string path)
    {
        using SafeFileHandle h = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;

        uint waitZero = 0;
        if (!DeviceIoControl(h, IOCTL_BATTERY_QUERY_TAG, ref waitZero, 4, out uint tag, 4, out _, IntPtr.Zero) || tag == 0)
            return null;

        var qInfo = new BATTERY_QUERY_INFORMATION { BatteryTag = tag, InformationLevel = 0 };
        var info = new BATTERY_INFORMATION();
        if (!DeviceIoControlInfo(h, IOCTL_BATTERY_QUERY_INFORMATION, ref qInfo, Marshal.SizeOf(qInfo), ref info, Marshal.SizeOf(info), out _, IntPtr.Zero))
            return null;

        // Skip system batteries or invalid full capacity.
        if ((info.Capabilities & BATTERY_SYSTEM_BATTERY) != 0) return null;
        if (info.FullChargedCapacity == 0 || info.FullChargedCapacity == uint.MaxValue) return null;

        var waitStatus = new BATTERY_WAIT_STATUS { BatteryTag = tag };
        var status = new BATTERY_STATUS();
        if (!DeviceIoControlStatus(h, IOCTL_BATTERY_QUERY_STATUS, ref waitStatus, Marshal.SizeOf(waitStatus), ref status, Marshal.SizeOf(status), out _, IntPtr.Zero))
            return null;
        if (status.Capacity == uint.MaxValue) return null;

        int pct = (int)Math.Min(100, (status.Capacity * 100UL + info.FullChargedCapacity / 2UL) / info.FullChargedCapacity);
        bool charging = (status.PowerState & BATTERY_CHARGING) != 0;

        string name = QueryDeviceName(h, tag) ?? "HID Battery";
        return new DeviceBatteryInfo($"hidbatt:{path.GetHashCode():X8}", name, BatteryDeviceKind.Earbuds, "USB HID", true, pct, charging);
    }

    private static string? QueryDeviceName(SafeFileHandle h, uint tag)
    {
        var q = new BATTERY_QUERY_INFORMATION { BatteryTag = tag, InformationLevel = 4 }; // BatteryDeviceName
        byte[] buf = new byte[256];
        if (!DeviceIoControlName(h, IOCTL_BATTERY_QUERY_INFORMATION, ref q, Marshal.SizeOf(q), buf, buf.Length, out int n, IntPtr.Zero) || n <= 2)
            return null;
        string s = System.Text.Encoding.Unicode.GetString(buf, 0, n).TrimEnd('\0').Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_QUERY_INFORMATION
    {
        public uint BatteryTag;
        public int InformationLevel;
        public uint AtRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_INFORMATION
    {
        public uint Capabilities;
        public byte Technology;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public byte[] Reserved;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] Chemistry;
        public uint DesignedCapacity;
        public uint FullChargedCapacity;
        public uint DefaultAlert1;
        public uint DefaultAlert2;
        public uint CriticalBias;
        public uint CycleCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_WAIT_STATUS
    {
        public uint BatteryTag;
        public uint Timeout;
        public uint PowerState;
        public uint LowCapacity;
        public uint HighCapacity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_STATUS
    {
        public uint PowerState;
        public uint Capacity;
        public uint Voltage;
        public int Rate;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, out SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint code, ref uint inBuf, int inSize, out uint outBuf, int outSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    private static extern bool DeviceIoControlInfo(SafeFileHandle hDevice, uint code, ref BATTERY_QUERY_INFORMATION inBuf, int inSize, ref BATTERY_INFORMATION outBuf, int outSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    private static extern bool DeviceIoControlStatus(SafeFileHandle hDevice, uint code, ref BATTERY_WAIT_STATUS inBuf, int inSize, ref BATTERY_STATUS outBuf, int outSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    private static extern bool DeviceIoControlName(SafeFileHandle hDevice, uint code, ref BATTERY_QUERY_INFORMATION inBuf, int inSize, byte[] outBuf, int outSize, out int returned, IntPtr overlapped);
}

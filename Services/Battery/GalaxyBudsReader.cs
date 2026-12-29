using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;

namespace DesktopWidgets.Services.Battery;

/// <summary>
/// Port of Wireless-Device-Battery-Monitor-3.1 galaxy_buds.rs + bt_link.rs with automatic
/// Windows DEVPKEY_Bluetooth_Battery fallback when RFCOMM is busy (e.g., Galaxy Buds app open).
/// </summary>
public sealed class GalaxyBudsReader
{
    private const string DeviceKey = "earbuds:galaxy_buds_3";
    private const string DeviceName = "Galaxy Buds 3";

    private static readonly Guid ServiceModern = new("2E73A4AD-332D-41FC-90E2-16BEF06523F2");
    private static readonly Guid ServiceSpp = new("00001101-0000-1000-8000-00805F9B34FB");
    private static readonly Guid ServiceLegacy = new("00001102-0000-1000-8000-00805F9B34FD");

    // SetupAPI device property keys (from sdi.rs).
    private static readonly DEVPROPKEY KeyFriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    private static readonly DEVPROPKEY KeyContainerId = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    private static readonly DEVPROPKEY KeyIsConnected = new(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 15);
    private static readonly DEVPROPKEY KeyBtBattery = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);

    private const uint DIGCF_ALLCLASSES = 0x00000004;
    private const uint DIGCF_PRESENT = 0x00000002;
    private const int AF_BTH = 32;
    private const int SOCK_STREAM = 1;
    private const int BTHPROTO_RFCOMM = 3;
    private const int SOL_SOCKET = 0xFFFF;
    private const int SO_RCVTIMEO = 0x1006;
    private const int SO_SNDTIMEO = 0x1005;

    private static readonly object WsaLock = new();
    private static bool _wsaStarted;

    private (int? L, int? R, int? Case, DateTime At)? _lastRfcomm;

    public DeviceBatteryInfo? Read()
    {
        var btDevice = FindConnectedGalaxyBuds();
        if (btDevice is null)
            return null;

        string displayName = string.IsNullOrWhiteSpace(btDevice.Name) ? DeviceName : btDevice.Name;

        // 1. Try RFCOMM passive status read (writes nothing; max every ~5 min to avoid draining buds).
        if (!_lastRfcomm.HasValue || DateTime.UtcNow - _lastRfcomm.Value.At >= TimeSpan.FromMinutes(3))
        {
            var rfcomm = TryReadRfcomm(btDevice.Address);
            if (rfcomm.HasValue)
            {
                _lastRfcomm = (rfcomm.Value.Left, rfcomm.Value.Right, rfcomm.Value.Case, DateTime.UtcNow);
            }
        }

        if (_lastRfcomm.HasValue && DateTime.UtcNow - _lastRfcomm.Value.At < TimeSpan.FromMinutes(11))
        {
            int? weaker = GetWeaker(_lastRfcomm.Value.L, _lastRfcomm.Value.R);
            return new DeviceBatteryInfo(
                DeviceKey, displayName, BatteryDeviceKind.Earbuds, "Bluetooth",
                IsConnected: true,
                Percent: weaker ?? _lastRfcomm.Value.Case,
                IsCharging: false,
                LeftPercent: _lastRfcomm.Value.L,
                RightPercent: _lastRfcomm.Value.R,
                CasePercent: _lastRfcomm.Value.Case);
        }

        // 2. Fallback: Windows DEVPKEY_Bluetooth_Battery (HFP/GATT).
        int? winLevel = btDevice.WindowsBatteryPercent;
        if (winLevel.HasValue)
        {
            return new DeviceBatteryInfo(
                DeviceKey, displayName, BatteryDeviceKind.Earbuds, "Bluetooth",
                IsConnected: true,
                Percent: winLevel.Value,
                IsCharging: false,
                StatusNote: Loc.BatteryWinFallback);
        }

        return new DeviceBatteryInfo(
            DeviceKey, displayName, BatteryDeviceKind.Earbuds, "Bluetooth",
            IsConnected: true,
            Percent: null,
            IsCharging: false,
            StatusNote: Loc.BatteryCloseBudsApp);
    }

    private static int? GetWeaker(int? a, int? b)
    {
        if (a.HasValue && b.HasValue) return Math.Min(a.Value, b.Value);
        return a ?? b;
    }

    private sealed record BtBudsNode(ulong Address, string Name, int? WindowsBatteryPercent);

    private static BtBudsNode? FindConnectedGalaxyBuds()
    {
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, "BTHENUM", IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
        if (set == new IntPtr(-1) || set == IntPtr.Zero) return null;

        try
        {
            var devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            var containerBatteries = new Dictionary<Guid, int>();
            var candidates = new List<(ulong Addr, string Name, Guid? Container, bool Connected)>();

            uint i = 0;
            while (SetupDiEnumDeviceInfo(set, i++, ref devData))
            {
                string? instanceId = GetDeviceInstanceId(set, ref devData);
                if (string.IsNullOrEmpty(instanceId)) continue;

                Guid? container = GetGuidProperty(set, ref devData, KeyContainerId);
                byte? bat = GetByteProperty(set, ref devData, KeyBtBattery);
                if (container.HasValue && bat.HasValue && bat.Value <= 100)
                {
                    containerBatteries[container.Value] = bat.Value;
                }

                if (!instanceId.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase)) continue;
                if (instanceId.Length < 24) continue;

                string hex = instanceId.Substring(12, 12);
                if (!ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong addr)) continue;

                string? name = GetStringProperty(set, ref devData, KeyFriendlyName);
                bool connected = GetBoolProperty(set, ref devData, KeyIsConnected) ?? false;

                if (name is not null && name.Contains("galaxy buds", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add((addr, name, container, connected));
                }
            }

            var active = candidates.Find(c => c.Connected);
            if (active.Addr == 0) return null;

            int? fallbackBat = active.Container.HasValue && containerBatteries.TryGetValue(active.Container.Value, out int b)
                ? b
                : null;

            return new BtBudsNode(active.Addr, active.Name, fallbackBat);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static (int? Left, int? Right, int? Case)? TryReadRfcomm(ulong btAddr)
    {
        if (!EnsureWsaStarted()) return null;

        var attempts = new[]
        {
            (Service: ServiceModern, Legacy: false),
            (Service: ServiceSpp, Legacy: false),
            (Service: ServiceLegacy, Legacy: true)
        };

        foreach (var (service, legacy) in attempts)
        {
            IntPtr sock = socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
            if (sock == new IntPtr(-1) || sock == IntPtr.Zero) continue;

            try
            {
                SetSocketTimeout(sock, SO_SNDTIMEO, 3000);
                SetSocketTimeout(sock, SO_RCVTIMEO, 700);

                var addr = new SOCKADDR_BTH
                {
                    addressFamily = AF_BTH,
                    btAddr = btAddr,
                    serviceClassId = service,
                    port = 0
                };

                if (connect(sock, ref addr, Marshal.SizeOf<SOCKADDR_BTH>()) != 0)
                    continue;

                var stream = new List<byte>(512);
                byte[] chunk = new byte[512];
                var deadline = DateTime.UtcNow.AddMilliseconds(3000);

                while (DateTime.UtcNow < deadline && stream.Count < 8192)
                {
                    int n = recv(sock, chunk, chunk.Length, 0);
                    if (n <= 0) break;

                    for (int k = 0; k < n; k++) stream.Add(chunk[k]);

                    var found = FindFrame(stream.ToArray(), legacy);
                    if (found.HasValue) return found;
                }
            }
            catch
            {
                // Continue to fallback UUID.
            }
            finally
            {
                closesocket(sock);
            }
        }

        return null;
    }

    private static (int? Left, int? Right, int? Case)? FindFrame(byte[] stream, bool legacy)
    {
        for (int i = 0; i < stream.Length; i++)
        {
            var parsed = ParseFrame(stream, i, legacy);
            if (parsed.HasValue) return parsed;
        }
        return null;
    }

    private static (int? Left, int? Right, int? Case)? ParseFrame(byte[] f, int offset, bool legacy)
    {
        byte start = legacy ? (byte)0xFE : (byte)0xFD;
        byte stop = legacy ? (byte)0xEE : (byte)0xDD;

        if (offset >= f.Length || f[offset] != start) return null;
        if (offset + 3 >= f.Length) return null;

        int size;
        if (legacy)
        {
            size = f[offset + 2];
        }
        else
        {
            ushort header = (ushort)(f[offset + 1] | (f[offset + 2] << 8));
            if ((header & 0x2000) != 0) return null; // firmware fragment
            size = header & 0x3FF;
        }

        if (size < 3 || offset + 3 + size >= f.Length) return null;
        if (f[offset + 3 + size] != stop) return null;

        int bodyStart = offset + 3;
        int dataLen = size - 2;
        ushort expectedCrc = (ushort)(f[bodyStart + dataLen] | (f[bodyStart + dataLen + 1] << 8));
        if (Crc16Xmodem(f, bodyStart, dataLen) != expectedCrc) return null;

        byte id = f[bodyStart];
        int first = id switch
        {
            0x61 => 2,
            0x60 => 1,
            _ => -1
        };
        if (first < 0) return null;

        int payloadStart = bodyStart + 1;
        int payloadLen = dataLen - 1;

        int? Level(int idx)
        {
            if (idx < 0 || idx >= payloadLen) return null;
            byte v = f[payloadStart + idx];
            return v >= 1 && v <= 100 ? v : null;
        }

        return (Level(first), Level(first + 1), legacy ? null : Level(first + 5));
    }

    private static ushort Crc16Xmodem(byte[] data, int offset, int length)
    {
        ushort crc = 0;
        for (int i = 0; i < length; i++)
        {
            crc ^= (ushort)(data[offset + i] << 8);
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }
        return crc;
    }

    private static bool EnsureWsaStarted()
    {
        lock (WsaLock)
        {
            if (_wsaStarted) return true;
            byte[] wsaData = new byte[408];
            _wsaStarted = WSAStartup(0x0202, wsaData) == 0;
            return _wsaStarted;
        }
    }

    private static void SetSocketTimeout(IntPtr sock, int opt, int ms)
    {
        byte[] val = BitConverter.GetBytes(ms);
        setsockopt(sock, SOL_SOCKET, opt, val, val.Length);
    }

    private static string? GetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA data)
    {
        var sb = new StringBuilder(256);
        return SetupDiGetDeviceInstanceIdW(set, ref data, sb, sb.Capacity, out _) ? sb.ToString() : null;
    }

    private static string? GetStringProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        byte[] buf = new byte[512];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out uint propType, buf, (uint)buf.Length, out uint req, 0) || propType != 18)
            return null;
        return Encoding.Unicode.GetString(buf, 0, (int)req).TrimEnd('\0');
    }

    private static bool? GetBoolProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        byte[] buf = new byte[4];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out uint propType, buf, (uint)buf.Length, out _, 0) || propType != 17)
            return null;
        return buf[0] != 0;
    }

    private static byte? GetByteProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        byte[] buf = new byte[4];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out uint propType, buf, (uint)buf.Length, out _, 0) || propType != 3)
            return null;
        return buf[0];
    }

    private static Guid? GetGuidProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        byte[] buf = new byte[16];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out uint propType, buf, (uint)buf.Length, out _, 0) || propType != 13)
            return null;
        return new Guid(buf);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
        public DEVPROPKEY(Guid fmtid, uint pid) { this.fmtid = fmtid; this.pid = pid; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SOCKADDR_BTH
    {
        public ushort addressFamily;
        public ulong btAddr;
        public Guid serviceClassId;
        public uint port;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, ref DEVPROPKEY propertyKey, out uint propertyType, byte[] propertyBuffer, uint propertyBufferSize, out uint requiredSize, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("ws2_32.dll")]
    private static extern int WSAStartup(ushort wVersionRequested, byte[] lpWSAData);

    [DllImport("ws2_32.dll")]
    private static extern IntPtr socket(int af, int type, int protocol);

    [DllImport("ws2_32.dll")]
    private static extern int connect(IntPtr s, ref SOCKADDR_BTH name, int namelen);

    [DllImport("ws2_32.dll")]
    private static extern int recv(IntPtr s, byte[] buf, int len, int flags);

    [DllImport("ws2_32.dll")]
    private static extern int setsockopt(IntPtr s, int level, int optname, byte[] optval, int optlen);

    [DllImport("ws2_32.dll")]
    private static extern int closesocket(IntPtr s);
}

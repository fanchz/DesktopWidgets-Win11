using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using DesktopWidgets.Models;

namespace DesktopWidgets.Services.Battery;

/// <summary>
/// Universal Windows Bluetooth battery reader (BTHENUM + BTHLE) using SetupAPI
/// DEVPKEY_Bluetooth_Battery — shows any connected Bluetooth device Windows reports
/// in Settings > Bluetooth & devices, skipping devices already claimed by dedicated readers.
/// </summary>
public sealed class GenericBluetoothBatteryReader
{
    private static readonly DEVPROPKEY KeyFriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    private static readonly DEVPROPKEY KeyContainerId = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    private static readonly DEVPROPKEY KeyIsConnected = new(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 15);
    private static readonly DEVPROPKEY KeyBtBattery = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    private static readonly DEVPROPKEY KeyClassOfDevice = new(new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"), 10);

    private const uint DIGCF_ALLCLASSES = 0x00000004;
    private const uint DIGCF_PRESENT = 0x00000002;

    private static readonly string[] ServiceSuffixes =
    {
        " Hands-Free AG", " Hands-Free", " Avrcp Transport", " Stereo", " Audio Gateway"
    };

    public List<DeviceBatteryInfo> ReadAll(IEnumerable<string> claimedNames)
    {
        var claimed = claimedNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(NormalizeName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var byContainer = new Dictionary<Guid, ContainerEntry>();

        foreach (string enumerator in new[] { "BTHENUM", "BTHLE" })
        {
            ScanEnumerator(enumerator, byContainer);
        }

        var results = new List<DeviceBatteryInfo>();
        foreach (var (containerId, entry) in byContainer)
        {
            if (!entry.BatteryPercent.HasValue || string.IsNullOrWhiteSpace(entry.Name))
                continue;

            // Only show actively connected devices (or unknown connection state with a live battery property).
            if (entry.IsConnected == false)
                continue;

            string cleanName = StripServiceSuffix(entry.Name);
            string normalized = NormalizeName(cleanName);
            if (claimed.Contains(normalized) || claimed.Any(c => normalized.Contains(c, StringComparison.OrdinalIgnoreCase) || c.Contains(normalized, StringComparison.OrdinalIgnoreCase)))
                continue;

            results.Add(new DeviceBatteryInfo(
                Key: $"bt:{containerId:N}",
                Name: cleanName,
                Kind: GuessKind(cleanName, entry.ClassOfDevice),
                ConnectionLabel: "Bluetooth",
                IsConnected: true,
                Percent: entry.BatteryPercent.Value,
                IsCharging: false));
        }

        return results.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private sealed class ContainerEntry
    {
        public string? Name;
        public byte? BatteryPercent;
        public bool? IsConnected;
        public uint ClassOfDevice;
    }

    private static void ScanEnumerator(string enumerator, Dictionary<Guid, ContainerEntry> map)
    {
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, enumerator, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
        if (set == new IntPtr(-1) || set == IntPtr.Zero) return;

        try
        {
            var devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            uint i = 0;

            while (SetupDiEnumDeviceInfo(set, i++, ref devData))
            {
                Guid? container = GetGuidProperty(set, ref devData, KeyContainerId);
                if (!container.HasValue || container.Value == Guid.Empty) continue;

                string? instanceId = GetDeviceInstanceId(set, ref devData);
                string? name = GetStringProperty(set, ref devData, KeyFriendlyName);
                byte? bat = GetByteProperty(set, ref devData, KeyBtBattery);
                bool? conn = GetBoolProperty(set, ref devData, KeyIsConnected);
                uint? cod = GetUInt32Property(set, ref devData, KeyClassOfDevice);

                if (!map.TryGetValue(container.Value, out var entry))
                {
                    entry = new ContainerEntry();
                    map[container.Value] = entry;
                }

                // Prefer the root DEV_ node's friendly name (no service suffix).
                bool isRoot = instanceId is not null &&
                    (instanceId.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase) ||
                     instanceId.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrWhiteSpace(name) && (isRoot || string.IsNullOrWhiteSpace(entry.Name)))
                    entry.Name = name;

                if (bat.HasValue && bat.Value <= 100)
                    entry.BatteryPercent = bat.Value;

                if (isRoot && conn.HasValue)
                    entry.IsConnected = conn.Value;
                else if (conn == true && !entry.IsConnected.HasValue)
                    entry.IsConnected = true;

                if (cod.HasValue && cod.Value != 0)
                    entry.ClassOfDevice = cod.Value;
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static BatteryDeviceKind GuessKind(string name, uint cod)
    {
        if (cod != 0)
        {
            uint major = (cod >> 8) & 0x1F;
            uint minor = (cod >> 2) & 0x3F;
            if (major == 0x04) return BatteryDeviceKind.Earbuds;
            if (major == 0x05)
            {
                if ((minor & 0x0F) is 0x01 or 0x02) return BatteryDeviceKind.Gamepad;
                if ((minor >> 4) == 2) return BatteryDeviceKind.Mouse;
            }
        }

        string lower = name.ToLowerInvariant();
        if (lower.Contains("mouse") || lower.Contains("мышь")) return BatteryDeviceKind.Mouse;
        if (lower.Contains("controller") || lower.Contains("gamepad") || lower.Contains("xbox") || lower.Contains("dual") || lower.Contains(" геймпад"))
            return BatteryDeviceKind.Gamepad;
        return BatteryDeviceKind.Earbuds;
    }

    private static string StripServiceSuffix(string name)
    {
        foreach (string suffix in ServiceSuffixes)
        {
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return name[..^suffix.Length].Trim();
        }
        return name.Trim();
    }

    private static string NormalizeName(string name) => StripServiceSuffix(name).Trim().ToLowerInvariant();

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

    private static uint? GetUInt32Property(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        byte[] buf = new byte[4];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out uint propType, buf, (uint)buf.Length, out _, 0) || propType != 7)
            return null;
        return BitConverter.ToUInt32(buf, 0);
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
}

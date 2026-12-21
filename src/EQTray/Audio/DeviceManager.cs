using System.Runtime.InteropServices;

namespace EQTray.Audio;

public sealed record PlaybackDevice(int Index, string Name, int Channels);

public sealed record RecordingDevice(int Index, string Name);

/// <summary>
/// Device enumeration through winmm. The audio path deliberately does not use WASAPI.
/// </summary>
internal static class DeviceManager
{
    private const uint WaveMapper = 0xFFFFFFFF;

    public static List<PlaybackDevice> GetPlaybackDevices()
    {
        var devices = new List<PlaybackDevice>();
        var count = (int)waveOutGetNumDevs();
        for (var i = 0; i < count; i++)
        {
            var caps = new WaveOutCaps();
            if (waveOutGetDevCaps(new UIntPtr((uint)i), ref caps, Marshal.SizeOf<WaveOutCaps>()) == 0)
            {
                var name = caps.ProductName?.Trim() ?? string.Empty;
                if (name.Length > 0)
                {
                    devices.Add(new PlaybackDevice(i, name, caps.Channels));
                }
            }
        }

        return devices;
    }

    public static string? GetDefaultPlaybackName()
    {
        var caps = new WaveOutCaps();
        return waveOutGetDevCaps(new UIntPtr(WaveMapper), ref caps, Marshal.SizeOf<WaveOutCaps>()) == 0
            ? caps.ProductName?.Trim()
            : null;
    }

    public static List<RecordingDevice> GetRecordingDevices()
    {
        var devices = new List<RecordingDevice>();
        var count = (int)waveInGetNumDevs();
        for (var i = 0; i < count; i++)
        {
            var caps = new WaveInCaps();
            if (waveInGetDevCaps(new UIntPtr((uint)i), ref caps, Marshal.SizeOf<WaveInCaps>()) == 0)
            {
                var name = caps.ProductName?.Trim() ?? string.Empty;
                if (name.Length > 0)
                {
                    devices.Add(new RecordingDevice(i, name));
                }
            }
        }

        return devices;
    }

    public static int FindRecordingDeviceContaining(string namePart)
    {
        return GetRecordingDevices()
            .FirstOrDefault(device => device.Name.Contains(namePart, StringComparison.OrdinalIgnoreCase))
            ?.Index ?? -1;
    }

    public static PlaybackDevice? ResolvePlaybackDevice(string? preferredName, string? defaultName)
    {
        var candidates = GetPlaybackDevices().Where(device => !IsVirtualCable(device.Name)).ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(preferredName))
        {
            var saved = candidates.FirstOrDefault(device => NamesMatch(device.Name, preferredName));
            if (saved is not null)
            {
                return saved;
            }
        }

        if (!string.IsNullOrWhiteSpace(defaultName))
        {
            var current = candidates.FirstOrDefault(device => NamesMatch(device.Name, defaultName));
            if (current is not null)
            {
                return current;
            }
        }

        return candidates[0];
    }

    public static bool IsVirtualCable(string name)
    {
        return name.Contains("CABLE", StringComparison.OrdinalIgnoreCase)
               || name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase);
    }

    private static bool NamesMatch(string a, string b)
    {
        return a.Equals(b, StringComparison.OrdinalIgnoreCase)
               || a.Contains(b, StringComparison.OrdinalIgnoreCase)
               || b.Contains(a, StringComparison.OrdinalIgnoreCase);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveOutCaps
    {
        public ushort ManufacturerId;
        public ushort ProductId;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ProductName;
        public uint Formats;
        public ushort Channels;
        public ushort Reserved;
        public uint Support;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveInCaps
    {
        public ushort ManufacturerId;
        public ushort ProductId;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ProductName;
        public uint Formats;
        public ushort Channels;
        public ushort Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int waveOutGetDevCaps(UIntPtr deviceId, ref WaveOutCaps caps, int size);

    [DllImport("winmm.dll")]
    private static extern uint waveInGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int waveInGetDevCaps(UIntPtr deviceId, ref WaveInCaps caps, int size);
}

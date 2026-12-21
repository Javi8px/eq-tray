using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace EQTray.Audio;

/// <summary>
/// Reads render endpoints and switches the Windows default playback device.
/// Windows does not have a public API for this, so the well-known IPolicyConfig
/// interface is used. Everything runs on a short-lived MTA thread.
/// </summary>
internal static class PolicyConfig
{
    private const string RenderKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
    private const string CaptureKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";
    private const string FriendlyNameId = "{a45c254e-df1c-4efd-8020-67d146a850e0},14";
    private const string DeviceDescriptionId = "{a45c254e-df1c-4efd-8020-67d146a850e0},2";
    private const string DeviceInterfaceNameId = "{b3f8fa53-0004-438e-9003-51a46e139bfc},6";
    public const string EqTrayCableName = "EQ Tray (VB-Audio Virtual Cable)";

    private static readonly Guid MmDeviceEnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid PolicyConfigClientClsid = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

    public static List<(string Id, string Name)> GetRenderEndpoints() => GetEndpoints(RenderKeyPath, "0.0.0");

    public static List<(string Id, string Name)> GetCaptureEndpoints() => GetEndpoints(CaptureKeyPath, "0.0.1");

    private static List<(string Id, string Name)> GetEndpoints(string keyPath, string rolePrefix)
    {
        var endpoints = new List<(string, string)>();
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var render = baseKey.OpenSubKey(keyPath);
            if (render is null)
            {
                return endpoints;
            }

            foreach (var id in render.GetSubKeyNames())
            {
                using var device = render.OpenSubKey(id);
                if (device?.GetValue("DeviceState") is int state && state != 1)
                {
                    continue;
                }

                using var properties = render.OpenSubKey(id + @"\Properties");
                var name = BuildEndpointName(properties);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    // MMDevice/PolicyConfig IDs add a flow prefix to the registry GUID:
                    // 0.0.0 for playback endpoints, 0.0.1 for recording endpoints.
                    endpoints.Add(("{" + rolePrefix + ".00000000}." + id, name));
                }
            }
        }
        catch
        {
            // An empty list means no endpoint was found; the caller reports that.
        }

        return endpoints;
    }

    private static string BuildEndpointName(RegistryKey? properties)
    {
        var friendly = properties?.GetValue(FriendlyNameId) as string;
        var description = properties?.GetValue(DeviceDescriptionId) as string;
        var interfaceName = properties?.GetValue(DeviceInterfaceNameId) as string;

        if (!string.IsNullOrWhiteSpace(friendly))
        {
            return friendly.Trim();
        }

        if (!string.IsNullOrWhiteSpace(description) && !string.IsNullOrWhiteSpace(interfaceName))
        {
            return $"{description.Trim()} ({interfaceName.Trim()})";
        }

        return (description ?? interfaceName)?.Trim() ?? string.Empty;
    }

    public static string? FindRenderEndpointId(string namePart)
    {
        return GetRenderEndpoints()
            .FirstOrDefault(endpoint => endpoint.Name.Contains(namePart, StringComparison.OrdinalIgnoreCase))
            .Id;
    }

    /// <summary>
    /// Finds the playback side of VB-Cable. Usually it is called "CABLE Input". If a tool
    /// renamed it, fall back to a 2-channel VB-Audio render endpoint.
    /// </summary>
    public static string? FindCableInputEndpointId(string? savedEndpointId = null)
    {
        var endpoints = GetRenderEndpoints();

        var saved = endpoints.FirstOrDefault(
            e => string.Equals(e.Id, savedEndpointId, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(saved.Id)
            && (saved.Name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase)
                || saved.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase)))
        {
            return saved.Id;
        }

        var owned = endpoints.FirstOrDefault(
            endpoint => endpoint.Name.StartsWith("EQ Tray", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(owned.Id))
        {
            return owned.Id;
        }

        var exact = endpoints.FirstOrDefault(
            endpoint => endpoint.Name.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(exact.Id))
        {
            return exact.Id;
        }

        // VB-Cable can expose more than one render input. When another app renamed
        // one of them (a named app endpoint), the generic VB-Audio endpoint is the
        // free one; it is the last VB-Audio endpoint in Windows' ordering.
        var virtualCable = endpoints
            .Where(e => e.Name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return virtualCable.Count > 0 ? virtualCable[^1].Id : null;
    }

    /// <summary>Renames the endpoint in Windows, like the Sound settings rename.</summary>
    public static bool RenameRenderEndpoint(string endpointId, string newName)
    {
        if (string.IsNullOrWhiteSpace(endpointId) || string.IsNullOrWhiteSpace(newName))
        {
            return false;
        }

        try
        {
            return RunCom(() =>
            {
                var client = (IPolicyConfig)CreateComObject(PolicyConfigClientClsid);
                try
                {
                    // Friendly name (full display name).
                    if (TrySetProperty(client, endpointId, 14, newName))
                    {
                        return true;
                    }

                    // Device description (Windows adds the interface name).
                    var shortName = newName;
                    var parenthesis = newName.IndexOf(" (", StringComparison.Ordinal);
                    if (parenthesis > 0)
                    {
                        shortName = newName[..parenthesis];
                    }

                    return TrySetProperty(client, endpointId, 2, shortName);
                }
                finally
                {
                    Marshal.ReleaseComObject(client);
                }
            });
        }
        catch
        {
            return false;
        }
    }

    private static bool TrySetProperty(IPolicyConfig client, string endpointId, int propertyId, string text)
    {
        var namePointer = Marshal.StringToCoTaskMemUni(text);
        try
        {
            var key = new PropertyKey
            {
                FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
                PropertyId = propertyId
            };
            var value = new PropVariant { ValueType = 31, Pointer1 = namePointer };
            // bFxStore = false: the normal endpoint property store.
            return client.SetPropertyValue(endpointId, false, ref key, ref value) == 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(namePointer);
        }
    }

    public static string? GetRenderEndpointName(string id)
    {
        foreach (var endpoint in GetRenderEndpoints())
        {
            if (string.Equals(endpoint.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return endpoint.Name;
            }
        }

        return null;
    }

    public static string? GetDefaultRenderEndpointId() => GetDefaultEndpointId(0);

    public static string? GetDefaultCaptureEndpointId() => GetDefaultEndpointId(1);

    private static string? GetDefaultEndpointId(int flow)
    {
        try
        {
            return RunCom(() =>
            {
                var enumerator = (IMMDeviceEnumerator)CreateComObject(MmDeviceEnumeratorClsid);
                try
                {
                    if (enumerator.GetDefaultAudioEndpoint(flow, 0, out var device) != 0 || device is null)
                    {
                        return null;
                    }

                    try
                    {
                        return device.GetId(out var id) == 0 ? id : null;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(enumerator);
                }
            });
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Disables or enables an endpoint, like the "Disable" item in the Windows sound panel.
    /// A disabled endpoint is not listed for apps and does not appear in the speaker list.
    /// </summary>
    public static bool SetEndpointVisible(string endpointId, bool visible)
    {
        if (string.IsNullOrWhiteSpace(endpointId))
        {
            return false;
        }

        try
        {
            return RunCom(() =>
            {
                var client = (IPolicyConfig)CreateComObject(PolicyConfigClientClsid);
                try
                {
                    return client.SetEndpointVisibility(endpointId, visible) == 0;
                }
                finally
                {
                    Marshal.ReleaseComObject(client);
                }
            });
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Hides the VB-Cable playback endpoints that EQ Tray does not use, such as
    /// "CABLE In 16ch". Only plain "CABLE ..." names are hidden: an endpoint that
    /// another audio tool renamed belongs to that tool and is left alone. Nothing is
    /// hidden until EQ Tray owns a named cable, so a failed rename cannot hide every cable.
    /// Returns the endpoints that were disabled.
    /// </summary>
    public static List<string> HideUnusedCableEndpoints(string ownedEndpointId)
    {
        var hidden = new List<string>();
        if (string.IsNullOrWhiteSpace(ownedEndpointId))
        {
            return hidden;
        }

        var endpoints = GetRenderEndpoints();
        if (!endpoints.Any(e => e.Name.StartsWith("EQ Tray", StringComparison.OrdinalIgnoreCase)))
        {
            return hidden;
        }

        foreach (var endpoint in endpoints)
        {
            if (string.Equals(endpoint.Id, ownedEndpointId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!endpoint.Name.StartsWith("CABLE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (SetEndpointVisible(endpoint.Id, false))
            {
                hidden.Add(endpoint.Id);
            }
        }

        return hidden;
    }

    public static bool SetDefaultRender(string endpointId, bool allRoles = true) =>
        SetDefaultEndpoint(endpointId, allRoles);

    public static bool SetDefaultCapture(string endpointId) => SetDefaultEndpoint(endpointId, true);

    private static bool SetDefaultEndpoint(string endpointId, bool allRoles)
    {
        if (string.IsNullOrWhiteSpace(endpointId))
        {
            return false;
        }

        try
        {
            return RunCom(() =>
            {
                var client = (IPolicyConfig)CreateComObject(PolicyConfigClientClsid);
                try
                {
                    var result = client.SetDefaultEndpoint(endpointId, ERole.eConsole);
                    if (allRoles)
                    {
                        result = client.SetDefaultEndpoint(endpointId, ERole.eMultimedia);
                        result = client.SetDefaultEndpoint(endpointId, ERole.eCommunications);
                    }

                    return result == 0;
                }
                finally
                {
                    Marshal.ReleaseComObject(client);
                }
            });
        }
        catch
        {
            return false;
        }
    }

    private static object CreateComObject(Guid clsid)
    {
        var type = Type.GetTypeFromCLSID(clsid, throwOnError: true)!;
        return Activator.CreateInstance(type)!;
    }

    private static T RunCom<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var comInitialized = CoInitializeEx(IntPtr.Zero, 0) >= 0;
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                if (comInitialized)
                {
                    CoUninitialize();
                }
            }
        })
        {
            IsBackground = true,
            Name = "EQTray.AudioDevice"
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException("The Windows audio device query timed out.");
        }

        if (error is not null)
        {
            throw error;
        }

        return result;
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    private enum ERole
    {
        eConsole = 0,
        eMultimedia = 1,
        eCommunications = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort ValueType;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr Pointer1;
        public IntPtr Pointer2;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr device);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr iface);

        [PreserveSig]
        int OpenPropertyStore(int access, out IntPtr properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetState(out int state);
    }

    [ComImport]
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig]
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName, out IntPtr format);

        [PreserveSig]
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
            [MarshalAs(UnmanagedType.Bool)] bool isDefault, out IntPtr format);

        [PreserveSig]
        int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName);

        [PreserveSig]
        int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName, IntPtr endpointFormat,
            IntPtr mixFormat);

        [PreserveSig]
        int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
            [MarshalAs(UnmanagedType.Bool)] bool isDefault, out long defaultPeriod, out long minimumPeriod);

        [PreserveSig]
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceName, ref long period);

        [PreserveSig]
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceName, out IntPtr mode);

        [PreserveSig]
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceName, IntPtr mode);

        [PreserveSig]
        int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
            [MarshalAs(UnmanagedType.Bool)] bool fxStore, ref PropertyKey key, out PropVariant value);

        [PreserveSig]
        int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
            [MarshalAs(UnmanagedType.Bool)] bool fxStore, ref PropertyKey key, ref PropVariant value);

        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceName, ERole role);

        [PreserveSig]
        int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
            [MarshalAs(UnmanagedType.Bool)] bool isVisible);
    }
}

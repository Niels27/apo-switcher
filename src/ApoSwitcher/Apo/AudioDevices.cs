using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ApoSwitcher.Apo;

/// <summary>A Windows playback endpoint, as read from the MMDevices registry.</summary>
/// <param name="Id">Endpoint GUID in braces, e.g. <c>{da7a9ba9-...}</c>. Stable until Windows re-creates the endpoint.</param>
/// <param name="Name">Device (interface) name, e.g. "FiiO K7".</param>
/// <param name="Connection">Connection name, e.g. "Speakers" or "Headphones".</param>
/// <param name="State">Raw DEVICE_STATE value; the low 4 bits are the state.</param>
/// <param name="ApoInstalled">Equalizer APO is currently registered in this endpoint's effects chain.</param>
/// <param name="EnhancementsDisabled">"Audio enhancements" is turned off for this endpoint, which stops all APOs including Equalizer APO.</param>
/// <param name="RestartPending">Equalizer APO was set up on this endpoint after Windows last started, so the audio engine has not loaded it yet.</param>
public sealed record AudioDevice(string Id, string Name, string Connection, int State, bool ApoInstalled, bool EnhancementsDisabled,
    bool RestartPending = false)
{
    public bool IsActive => (State & 0xF) == 1;

    public string DisplayName => $"{Name} ({Connection})";

    /// <summary>
    /// The text Equalizer APO matches <c>Device:</c> lines against: device name, connection name and GUID,
    /// space-separated. Writing all three (as Peace does) matches whether APO compares the whole string or a part of it.
    /// </summary>
    public string ApoDeviceString => $"{Name} {Connection} {Id}";
}

/// <summary>Enumerates playback devices and their Equalizer APO status from the registry (read-only, no admin needed).</summary>
public static class AudioDevices
{
    private const string RenderKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
    private const string ChildApoKey = @"SOFTWARE\EqualizerAPO\Child APOs";
    private const string DeviceDescProperty = "{a45c254e-df1c-4efd-8020-67d146a850e0},2";        // PKEY_Device_DeviceDesc
    private const string InterfaceNameProperty = "{b3f8fa53-0004-438e-9003-51a46e139bfc},6";     // PKEY_DeviceInterface_FriendlyName
    private const string DisableSysFxProperty = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";      // PKEY_AudioEndpoint_Disable_SysFx

    /// <summary>Equalizer APO's pre-mix and post-mix COM class IDs, as they appear in an endpoint's FxProperties.</summary>
    private static readonly string[] ApoClassIds =
    {
        "{EACD2258-FCAC-4FF4-B36D-419E924A6D79}",
        "{EC1CC9CE-FAED-4822-828A-82A81A6F018F}",
    };

    /// <summary>Reads all playback endpoints Windows knows about, including unplugged ones.</summary>
    /// <exception cref="InvalidOperationException">The MMDevices registry key cannot be opened.</exception>
    public static IReadOnlyList<AudioDevice> GetPlaybackDevices()
    {
        using var root = Registry.LocalMachine.OpenSubKey(RenderKey)
            ?? throw new InvalidOperationException($@"Cannot open HKLM\{RenderKey}; Windows audio device list is unavailable.");
        using var childApos = Registry.LocalMachine.OpenSubKey(ChildApoKey);
        var bootUtc = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

        var devices = new List<AudioDevice>();
        foreach (var id in root.GetSubKeyNames())
        {
            try
            {
                using var key = root.OpenSubKey(id);
                if (key is null) continue;
                using var props = key.OpenSubKey("Properties");
                using var fx = key.OpenSubKey("FxProperties");
                var apoInstalled = fx is not null && HasApo(fx);

                devices.Add(new AudioDevice(
                    Id: id.ToLowerInvariant(),
                    Name: props?.GetValue(InterfaceNameProperty) as string ?? "Unknown device",
                    Connection: props?.GetValue(DeviceDescProperty) as string ?? "Output",
                    State: key.GetValue("DeviceState") is int state ? state : 0,
                    ApoInstalled: apoInstalled,
                    EnhancementsDisabled: props?.GetValue(DisableSysFxProperty) is int sysFx && sysFx == 1,
                    RestartPending: apoInstalled && ApoSetUpAfter(childApos, id, bootUtc)));
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                Log.Warn("device_read_failed", ("id", id), ("error", ex.Message));
            }
        }
        return devices;
    }

    /// <summary>
    /// Whether the Equalizer APO Configurator registered this endpoint after <paramref name="bootUtc"/>.
    /// The Configurator writes <c>HKLM\SOFTWARE\EqualizerAPO\Child APOs\{endpoint}</c> when a device is ticked,
    /// and Windows only loads a newly registered APO into the audio engine at the next restart. Nothing else
    /// writes that key, which makes its last-write time a reliable "set up since boot" signal.
    /// </summary>
    private static bool ApoSetUpAfter(RegistryKey? childApos, string id, DateTime bootUtc)
    {
        using var key = childApos?.OpenSubKey(id);
        if (key is null) return false;
        try
        {
            return LastWriteTimeUtc(key) > bootUtc;
        }
        catch (Win32Exception ex)
        {
            // Unknown is reported as "not pending": the device still shows, just without the restart hint.
            Log.Warn("apo_setup_time_unreadable", ("id", id), ("error", ex.Message));
            return false;
        }
    }

    /// <summary>The endpoint GUID of Windows' default playback device, or null when there is none or it cannot be read (logged).</summary>
    public static string? DefaultPlaybackId()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            var id = enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleConsole).GetId();
            // Core Audio ids look like "{0.0.0.00000000}.{endpoint guid}"; the registry uses only the GUID.
            return id[(id.LastIndexOf('.') + 1)..];
        }
        catch (COMException ex)
        {
            Log.Warn("default_device_unreadable", ("error", ex.Message));
            return null;
        }
    }

    private const int DataFlowRender = 0;
    private const int RoleConsole = 0;

    [ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
    private class MMDeviceEnumerator;

    // Only the methods up to the one used are declared; earlier ones hold their vtable slot and are never called.
    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        IMMDevice GetDefaultAudioEndpoint(int dataFlow, int role);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate();
        void OpenPropertyStore();
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetId();
    }

    /// <summary>A registry key's last-write time, which .NET's RegistryKey does not expose.</summary>
    /// <exception cref="Win32Exception">The key's information could not be queried.</exception>
    private static DateTime LastWriteTimeUtc(RegistryKey key)
    {
        var error = RegQueryInfoKey(key.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var fileTime);
        if (error != 0)
            throw new Win32Exception(error, $"Could not read the last-write time of {key.Name}.");
        return DateTime.FromFileTimeUtc(fileTime);
    }

    [DllImport("advapi32.dll", EntryPoint = "RegQueryInfoKeyW")]
    private static extern int RegQueryInfoKey(SafeRegistryHandle key, IntPtr className, IntPtr classLength, IntPtr reserved,
        IntPtr subKeys, IntPtr maxSubKeyLength, IntPtr maxClassLength, IntPtr values, IntPtr maxValueNameLength,
        IntPtr maxValueLength, IntPtr securityDescriptor, out long lastWriteTime);

    private static bool HasApo(RegistryKey fx)
    {
        foreach (var valueName in fx.GetValueNames())
        {
            var values = fx.GetValue(valueName) switch
            {
                string s => new[] { s },
                string[] many => many,
                _ => Array.Empty<string>(),
            };
            if (values.Any(v => ApoClassIds.Contains(v.Trim(), StringComparer.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }
}

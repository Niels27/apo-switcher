namespace ApoSwitcher.Apo;

/// <summary>Result of a health check: problems that mean the EQ is not (fully) being applied.</summary>
/// <param name="Problems">Human-readable problems; empty when everything works.</param>
/// <param name="ConfigChanged">Equalizer APO's config files differ from what APO Switcher wrote, which Repair fixes.</param>
/// <param name="WaitingForRestart">The only problems are devices that start working after a Windows restart.</param>
public sealed record HealthReport(IReadOnlyList<string> Problems, bool ConfigChanged = false, bool WaitingForRestart = false)
{
    public bool Healthy => Problems.Count == 0;
}

/// <summary>
/// Detects the ways the EQ silently stops working: Equalizer APO uninstalled, Windows (or a driver update)
/// removing APO from a device, audio enhancements switched off, another program rewriting config.txt,
/// Windows re-creating a device under a new ID, or APO set up on a device but not loaded until the next restart.
/// It reads configuration and registry state, not live audio.
/// </summary>
public static class HealthCheck
{
    /// <param name="apo">The APO installation, or null if not installed.</param>
    /// <param name="devices">All playback devices currently known to Windows.</param>
    /// <param name="selectedIds">Device IDs the user ticked.</param>
    /// <param name="enabled">Whether the EQ is switched on.</param>
    /// <param name="expectedOwnFile">What ApoSwitcher.txt should contain.</param>
    public static HealthReport Run(ApoInstall? apo, IReadOnlyList<AudioDevice> devices,
        IReadOnlyCollection<string> selectedIds, bool enabled, string expectedOwnFile)
    {
        var problems = new List<string>();
        if (apo is null)
        {
            problems.Add("Equalizer APO is not installed.");
            return new HealthReport(problems);
        }
        if (!File.Exists(apo.EngineDll))
            problems.Add("Equalizer APO's engine (EqualizerAPO.dll) is missing. Reinstall Equalizer APO.");

        if (!enabled)
            return new HealthReport(problems);

        var configChanged = !ApoConfig.IsIncluded(apo) || !ApoConfig.OwnFileMatches(apo, expectedOwnFile);
        if (configChanged)
            problems.Add("Another program changed Equalizer APO's config files. Click Repair.");

        if (selectedIds.Count == 0)
            problems.Add("No playback device is ticked, so the EQ applies nowhere.");

        var restartPending = 0;
        foreach (var id in selectedIds)
        {
            var device = devices.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (device is null)
                problems.Add("A ticked device no longer exists. Windows may have re-created it under a new ID; tick it again.");
            else if (DeviceProblem(device) is { } problem)
            {
                problems.Add($"{device.DisplayName}: {problem}");
                if (WaitingForRestart(device)) restartPending++;
            }
        }
        return new HealthReport(problems, configChanged, problems.Count > 0 && problems.Count == restartPending);
    }

    /// <summary>Why APO cannot process this device, or null if it can. Unplugged devices are not a problem.</summary>
    public static string? DeviceProblem(AudioDevice device)
    {
        if (!device.IsActive) return null;
        if (!device.ApoInstalled)
            return "Equalizer APO is not set up on this device (a Windows or driver update can remove it). Click Set up devices, tick it, then restart Windows.";
        if (device.RestartPending)
            return "Equalizer APO was set up on this device after Windows started. Restart Windows to activate it.";
        if (device.EnhancementsDisabled)
            return "Audio enhancements are turned off for this device in Windows Sound settings, which blocks the EQ.";
        return null;
    }

    /// <summary>The device's only problem is that Windows has not restarted since APO was set up on it.</summary>
    public static bool WaitingForRestart(AudioDevice device) => device.IsActive && device.ApoInstalled && device.RestartPending;

    /// <summary>Short status for the device list.</summary>
    public static string DeviceStatus(AudioDevice device) =>
        !device.IsActive ? "Unplugged"
        : !device.ApoInstalled ? "Not set up"
        : device.RestartPending ? "Restart needed"
        : device.EnhancementsDisabled ? "Enhancements off"
        : "Ready";
}

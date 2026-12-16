using Microsoft.Win32;

namespace ApoSwitcher;

/// <summary>
/// Start-with-Windows via the per-user Run key. With "start minimized" the entry passes <c>--tray</c>, so the
/// app starts hidden in the tray; without it the window opens at login.
/// </summary>
internal static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "APO Switcher";

    private const string TrayArgument = "--tray";
    private static string ExeCommand => $"\"{Environment.ProcessPath}\"";

    private static string? Current
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) as string;
        }
    }

    /// <summary>True when the Run entry exists and points at this executable.</summary>
    public static bool IsEnabled => Current?.StartsWith(ExeCommand, StringComparison.OrdinalIgnoreCase) ?? false;

    /// <summary>True when the Run entry starts the app hidden in the tray.</summary>
    public static bool IsMinimized => IsEnabled && Current!.EndsWith(TrayArgument, StringComparison.OrdinalIgnoreCase);

    /// <summary>Adds, updates or removes the Run entry.</summary>
    /// <param name="enabled">Start with Windows at all.</param>
    /// <param name="minimized">Start hidden in the tray instead of opening the window.</param>
    public static void Set(bool enabled, bool minimized)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(ValueName, minimized ? $"{ExeCommand} {TrayArgument}" : ExeCommand);
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        Log.Info("startup_changed", ("enabled", enabled), ("minimized", minimized));
    }
}

using System.Diagnostics;
using System.Text;
using ApoSwitcher.Presets;
using Microsoft.Win32;

namespace ApoSwitcher.Apo;

/// <summary>Where Equalizer APO is installed, read from its own registry key.</summary>
public sealed record ApoInstall(string InstallPath, string ConfigPath)
{
    public string EngineDll => Path.Combine(InstallPath, "EqualizerAPO.dll");
    public string Configurator => Path.Combine(InstallPath, "Configurator.exe");
    public string ConfigFile => Path.Combine(ConfigPath, "config.txt");
    public string OwnFile => Path.Combine(ConfigPath, ApoConfig.OwnFileName);

    /// <summary>Finds the installation, or returns null when Equalizer APO is not installed.</summary>
    public static ApoInstall? Find()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
        if (key?.GetValue("InstallPath") is not string install || key.GetValue("ConfigPath") is not string config)
            return null;
        return new ApoInstall(install, config);
    }

    /// <summary>Starts Equalizer APO's Configurator, which needs admin rights (Windows shows a UAC prompt).</summary>
    /// <returns>The started process, to wait for it to close; null if Windows did not return one.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">The user declined the UAC prompt (error 1223) or the file is missing.</exception>
    public Process? LaunchConfigurator() =>
        Process.Start(new ProcessStartInfo(Configurator) { UseShellExecute = true, Verb = "runas" });
}

/// <summary>
/// Writes the active preset into Equalizer APO's config folder. The app owns one file, <c>ApoSwitcher.txt</c>,
/// and makes <c>config.txt</c> include only that file. Equalizer APO watches the folder and reloads by itself.
/// </summary>
public static class ApoConfig
{
    public const string OwnFileName = "ApoSwitcher.txt";
    public const string IncludeLine = "Include: " + OwnFileName;
    private const string BackupSuffix = ".before-aposwitcher";

    /// <summary>
    /// Builds the contents of <c>ApoSwitcher.txt</c>. When the EQ is off, no preset is chosen or no device is
    /// selected, the file holds only comments, so Equalizer APO passes audio through untouched.
    /// </summary>
    public static string BuildOwnFile(EqPreset? preset, IReadOnlyList<AudioDevice> devices, bool enabled)
    {
        var sb = new StringBuilder();
        sb.Append("# Written by APO Switcher. Do not edit: changes are overwritten. Use the app instead.\n");

        if (!enabled || preset is null || devices.Count == 0)
        {
            sb.Append("# EQ is off.\n");
            return sb.ToString();
        }

        sb.Append("# Preset: ").Append(preset.Name.Replace('\n', ' ')).Append('\n');
        // ';' separates devices in APO's Device command, so it cannot appear inside one device's text.
        sb.Append("Device: ").Append(string.Join("; ", devices.Select(d => d.ApoDeviceString.Replace(";", "")))).Append('\n');
        sb.Append("Channel: all\n");
        sb.Append(ApoFormat.Serialize(preset));
        return sb.ToString();
    }

    /// <summary>Writes <c>ApoSwitcher.txt</c> and makes sure <c>config.txt</c> includes it.</summary>
    /// <exception cref="IOException">A config file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">No write access to the config folder.</exception>
    public static void Write(ApoInstall apo, string ownFileContent)
    {
        WriteAtomically(apo.OwnFile, ownFileContent);
        EnsureIncluded(apo);
    }

    /// <summary>True when config.txt contains exactly our include line and nothing else that would apply.</summary>
    public static bool IsIncluded(ApoInstall apo)
    {
        if (!File.Exists(apo.ConfigFile)) return false;
        var effective = File.ReadAllLines(apo.ConfigFile)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();
        return effective.Count == 1 && effective[0].Equals(IncludeLine, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when ApoSwitcher.txt on disk matches what the app last decided to write.</summary>
    public static bool OwnFileMatches(ApoInstall apo, string expected) =>
        File.Exists(apo.OwnFile) && File.ReadAllText(apo.OwnFile) == expected;

    /// <summary>
    /// Points config.txt at our file. The previous config.txt is kept once as <c>config.txt.before-aposwitcher</c>
    /// so whatever was there before (e.g. Peace's include) can be restored by hand.
    /// </summary>
    private static void EnsureIncluded(ApoInstall apo)
    {
        if (IsIncluded(apo)) return;

        var backup = apo.ConfigFile + BackupSuffix;
        if (File.Exists(apo.ConfigFile) && !File.Exists(backup))
        {
            File.Copy(apo.ConfigFile, backup);
            Log.Info("config_backed_up", ("backup", backup));
        }

        WriteAtomically(apo.ConfigFile,
            "# Managed by APO Switcher. The previous version of this file is in config.txt" + BackupSuffix + "\n" +
            IncludeLine + "\n");
        Log.Info("config_include_written", ("file", apo.ConfigFile));
    }

    /// <summary>
    /// Undoes everything this app did to the config folder: config.txt goes back to the copy saved before the
    /// first write, and our own file is deleted. Without a backup (config.txt did not exist), config.txt is emptied.
    /// </summary>
    /// <exception cref="IOException">A config file could not be restored or deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">No write access to the config folder.</exception>
    public static void Restore(ApoInstall apo)
    {
        var backup = apo.ConfigFile + BackupSuffix;
        if (File.Exists(backup))
            File.Move(backup, apo.ConfigFile, overwrite: true);
        else if (IsIncluded(apo))
            WriteAtomically(apo.ConfigFile, "");
        File.Delete(apo.OwnFile);
        Log.Info("config_restored", ("from_backup", File.Exists(apo.ConfigFile)));
    }

    // Write to a temp file and swap it in, so Equalizer APO never reloads a half-written file.
    private static void WriteAtomically(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, path, overwrite: true);
    }
}

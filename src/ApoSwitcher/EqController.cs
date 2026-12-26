using ApoSwitcher.Apo;
using ApoSwitcher.Presets;

namespace ApoSwitcher;

/// <summary>
/// The app's state and actions, independent of any window: which preset is active, on which devices,
/// writing that to Equalizer APO, and checking that it still works.
/// </summary>
internal sealed class EqController
{
    private readonly string _settingsPath;
    private EqPreset? _preview;

    /// <param name="dataDir">Folder holding settings.json, the presets folder and caches.</param>
    public EqController(string dataDir)
    {
        DataDir = dataDir;
        _settingsPath = Path.Combine(dataDir, "settings.json");
        Presets = new PresetStore(Path.Combine(dataDir, "presets"));
        Settings = AppSettings.Load(_settingsPath);
        RefreshDevices();

        if (Settings.IsNew)
        {
            // First run: pre-tick the devices Equalizer APO is already installed on, which is where the
            // previous EQ setup (e.g. Peace) was applying.
            Settings.DeviceIds = Devices.Where(d => d.IsActive && d.ApoInstalled).Select(d => d.Id).ToList();
            Settings.Save(_settingsPath);
            Log.Info("first_run_devices", ("devices", string.Join(",", Settings.DeviceIds)));
        }
    }

    public string DataDir { get; }
    public AppSettings Settings { get; }
    public PresetStore Presets { get; }
    public ApoInstall? Apo { get; private set; }
    public IReadOnlyList<AudioDevice> Devices { get; private set; } = Array.Empty<AudioDevice>();

    /// <summary>Endpoint GUID of Windows' default playback device, or null when unknown.</summary>
    public string? DefaultDeviceId { get; private set; }

    /// <summary>A newer release found by the last check, or null.</summary>
    public Online.UpdateInfo? AvailableUpdate { get; set; }

    /// <summary>Raised after a shortcut was set or removed.</summary>
    public event EventHandler? ShortcutsChanged;

    /// <summary>Raised after a successful apply.</summary>
    public event EventHandler? Applied;

    /// <summary>Raised after <see cref="Reset"/>; the app should exit without saving anything.</summary>
    public event EventHandler? ResetDone;

    /// <summary>Devices worth showing: connected ones, plus ticked ones even when unplugged.</summary>
    public IEnumerable<AudioDevice> VisibleDevices =>
        Devices.Where(d => d.IsActive || IsSelected(d.Id)).OrderBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase);

    public bool IsSelected(string id) => Settings.DeviceIds.Contains(id, StringComparer.OrdinalIgnoreCase);

    public bool IsFavorite(string preset) => Settings.Favorites.Contains(preset, StringComparer.OrdinalIgnoreCase);

    /// <summary>Preset names for menus: starred ones first, each group in the user's own order, then alphabetical.</summary>
    public IReadOnlyList<string> OrderedPresetNames() =>
        Presets.ListNames().OrderBy(n => IsFavorite(n) ? 0 : 1).ThenBy(OrderIndex).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Starred presets in list order. With more than <paramref name="max"/>, the most recently starred ones.</summary>
    public IReadOnlyList<string> RecentFavorites(int max)
    {
        var starred = OrderedPresetNames().Where(IsFavorite).ToList();
        var recent = Settings.Favorites.Where(f => starred.Contains(f, StringComparer.OrdinalIgnoreCase)).TakeLast(max).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return starred.Where(recent.Contains).ToList();
    }

    private int OrderIndex(string preset)
    {
        var index = Settings.PresetOrder.FindIndex(p => p.Equals(preset, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    /// <summary>Moves a preset to row <paramref name="index"/> of <see cref="OrderedPresetNames"/>.</summary>
    /// <exception cref="IOException">Saving the settings failed.</exception>
    public void MovePreset(string preset, int index)
    {
        var names = OrderedPresetNames().ToList();
        if (!names.Remove(preset)) return;
        names.Insert(Math.Clamp(index, 0, names.Count), preset);
        Settings.PresetOrder = names;
        Settings.SortedByDate = null;
        Settings.Save(_settingsPath);
    }

    /// <summary>Sorts the presets by name (A to Z) or date added (newest first); sorting again reverses it. Starred ones stay on top.</summary>
    /// <exception cref="IOException">Saving the settings failed.</exception>
    public void SortPresets(bool byDate)
    {
        Settings.PresetOrder = SortedNames(byDate, reversed: SortReversed(byDate) == false);
        Settings.SortedByDate = byDate;
        Settings.Save(_settingsPath);
    }

    /// <summary>Whether the presets are sorted this way (false) or in reverse (true); null when they are in another order.</summary>
    public bool? SortReversed(bool byDate)
    {
        if (Settings.SortedByDate != byDate) return null;
        var current = OrderedPresetNames();
        if (current.SequenceEqual(SortedNames(byDate, reversed: false))) return false;
        return current.SequenceEqual(SortedNames(byDate, reversed: true)) ? true : null;
    }

    private List<string> SortedNames(bool byDate, bool reversed)
    {
        var names = Presets.ListNames().AsEnumerable();
        if (byDate) names = names.OrderByDescending(Presets.AddedAt);
        if (reversed) names = names.Reverse();
        return names.OrderBy(n => IsFavorite(n) ? 0 : 1).ToList();
    }

    /// <summary>Stars or unstars a preset. Only the menu order changes, so nothing is applied.</summary>
    /// <exception cref="IOException">Saving the settings failed.</exception>
    public void SetFavorite(string preset, bool favorite)
    {
        Settings.Favorites.RemoveAll(f => f.Equals(preset, StringComparison.OrdinalIgnoreCase));
        if (favorite) Settings.Favorites.Add(preset);
        Settings.Save(_settingsPath);
    }

    /// <summary>The preset's shortcut, or <see cref="Keys.None"/>.</summary>
    public Keys ShortcutOf(string preset) =>
        Shortcuts().FirstOrDefault(s => s.Preset.Equals(preset, StringComparison.OrdinalIgnoreCase)).Keys;

    /// <summary>Every usable shortcut of a preset that still exists.</summary>
    public IEnumerable<(string Preset, Keys Keys)> Shortcuts() =>
        Settings.Shortcuts.Select(s => (s.Key, (Keys)s.Value))
            .Where(s => Shortcut.IsAllowed(s.Item2) && Presets.Exists(s.Item1));

    /// <summary>Gives a preset a shortcut, taking it from any other preset; <see cref="Keys.None"/> removes it.</summary>
    /// <exception cref="IOException">Saving the settings failed.</exception>
    public void SetShortcut(string preset, Keys keys)
    {
        foreach (var name in Settings.Shortcuts.Where(s => s.Key.Equals(preset, StringComparison.OrdinalIgnoreCase) || s.Value == (int)keys)
                     .Select(s => s.Key).ToList())
            Settings.Shortcuts.Remove(name);
        if (keys != Keys.None) Settings.Shortcuts[preset] = (int)keys;
        Settings.Save(_settingsPath);
        Log.Info("shortcut_set", ("preset", preset), ("keys", keys == Keys.None ? "none" : Shortcut.Format(keys)));
        ShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Re-reads the APO installation, the device list and the default device.</summary>
    public void RefreshDevices()
    {
        Apo = ApoInstall.Find();
        try
        {
            Devices = AudioDevices.GetPlaybackDevices();
        }
        catch (InvalidOperationException ex)
        {
            Log.Error("devices_unavailable", ex);
            Devices = Array.Empty<AudioDevice>();
        }
        DefaultDeviceId = AudioDevices.DefaultPlaybackId();
    }

    public void SelectPreset(string? name)
    {
        Settings.Preset = name;
        SaveAndApply();
    }

    public void SetEnabled(bool enabled)
    {
        Settings.Enabled = enabled;
        SaveAndApply();
    }

    /// <summary>Ticks or unticks devices, then applies once.</summary>
    public void SetDevicesSelected(IEnumerable<(string Id, bool Selected)> changes)
    {
        foreach (var (id, selected) in changes)
        {
            Settings.DeviceIds.RemoveAll(d => d.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (selected) Settings.DeviceIds.Add(id.ToLowerInvariant());
        }
        SaveAndApply();
    }

    /// <summary>Writes the current choice to Equalizer APO (also repairs config.txt if another program changed it).</summary>
    /// <exception cref="InvalidOperationException">Equalizer APO is not installed.</exception>
    /// <exception cref="FormatException">The active preset file is invalid.</exception>
    /// <exception cref="IOException">Writing the config failed.</exception>
    /// <exception cref="UnauthorizedAccessException">No write access to the config folder.</exception>
    public void Apply()
    {
        if (Apo is null)
            throw new InvalidOperationException("Equalizer APO is not installed, so there is nothing to apply the EQ with.");
        ApoConfig.Write(Apo, BuildOwnFile());
        Log.Info("applied", ("preset", Settings.Preset), ("enabled", Settings.Enabled),
            ("devices", string.Join(",", Settings.DeviceIds)));
        Applied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Checks whether the EQ is actually in effect. Call <see cref="RefreshDevices"/> first for fresh data.</summary>
    public HealthReport CheckHealth()
    {
        if (Settings.Preset is { } name && !Presets.Exists(name))
            return new HealthReport(new[] { $"The preset \"{name}\" was deleted or renamed. Pick another one." });

        string expected;
        try
        {
            expected = BuildOwnFile();
        }
        catch (Exception ex) when (ex is FormatException or IOException)
        {
            return new HealthReport(new[] { $"The preset \"{Settings.Preset}\" cannot be read: {ex.Message}" });
        }
        return HealthCheck.Run(Apo, Devices, Settings.DeviceIds, Settings.Enabled, expected);
    }

    /// <summary>The selected preset, or null when none is selected or it cannot be loaded (<see cref="CheckHealth"/> reports why).</summary>
    public EqPreset? LoadSelectedPreset()
    {
        if (Settings.Preset is not { } name || !Presets.Exists(name)) return null;
        try
        {
            return Presets.Load(name);
        }
        catch (Exception ex) when (ex is FormatException or IOException)
        {
            Log.Warn("preset_unreadable", ("name", name), ("error", ex.Message));
            return null;
        }
    }

    /// <summary>Imports a .peace or APO .txt preset file into the preset folder.</summary>
    /// <returns>The name the preset was saved under.</returns>
    /// <exception cref="FormatException">The file is not a valid preset.</exception>
    /// <exception cref="IOException">The file could not be read or saved.</exception>
    public string ImportFile(string path)
    {
        var preset = ReadFile(path);
        var saved = Presets.SaveAsNew(preset);
        Log.Info("preset_imported", ("file", path), ("name", saved), ("filters", preset.Filters.Count));
        return saved;
    }

    /// <summary>Reads a .peace or APO .txt preset file without saving it.</summary>
    /// <exception cref="FormatException">The file is not a valid preset.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    public static EqPreset ReadFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).Trim().TrimStart('.').Trim();
        var text = File.ReadAllText(path);
        return Path.GetExtension(path).Equals(".peace", StringComparison.OrdinalIgnoreCase)
            ? PeaceImporter.Parse(name, text)
            : ApoFormat.Parse(name, text);
    }

    /// <summary>Saves an edited preset, either over the one with the same name or as a new one.</summary>
    /// <returns>The name the preset was saved under.</returns>
    public string SavePreset(EqPreset preset, bool replace)
    {
        var name = preset.Name;
        if (replace) Presets.Replace(preset);
        else name = Presets.SaveAsNew(preset);
        Log.Info("preset_saved", ("name", name), ("replaced", replace), ("filters", preset.Filters.Count));
        return name;
    }

    /// <summary>Plays a preset that is not saved, until <see cref="EndPreview"/>. The selected preset stays selected.</summary>
    /// <exception cref="InvalidOperationException">Equalizer APO is not installed.</exception>
    /// <exception cref="IOException">Writing the config failed.</exception>
    /// <exception cref="UnauthorizedAccessException">No write access to the config folder.</exception>
    public void Preview(EqPreset preset)
    {
        if (Apo is null) throw new InvalidOperationException("Equalizer APO is not installed.");
        _preview = preset;
        ApoConfig.Write(Apo, BuildOwnFile());
    }

    /// <summary>Forgets the preview. Apply the selected preset afterwards.</summary>
    /// <returns>False when nothing was being previewed.</returns>
    public bool EndPreview()
    {
        var active = _preview is not null;
        _preview = null;
        return active;
    }

    /// <returns>The name the preset was saved under.</returns>
    public string AddPreset(EqPreset preset) => Presets.SaveAsNew(preset);

    /// <summary>Moves a preset to the Recycle Bin; if it was active, the EQ is switched to no preset.</summary>
    public void DeletePreset(string name)
    {
        Presets.Delete(name);
        Log.Info("preset_deleted", ("name", name));
        if (IsFavorite(name)) SetFavorite(name, false);
        if (ShortcutOf(name) != Keys.None || Settings.Shortcuts.ContainsKey(name)) SetShortcut(name, Keys.None);
        if (string.Equals(Settings.Preset, name, StringComparison.OrdinalIgnoreCase))
            SelectPreset(null);
    }

    /// <summary>Saves a setting that does not change what Equalizer APO applies.</summary>
    /// <exception cref="IOException">Saving the settings failed.</exception>
    public void SaveSettings() => Settings.Save(_settingsPath);

    /// <summary>
    /// Returns the system to how it was before this app: Equalizer APO's config restored, startup entry removed,
    /// settings deleted. Presets are kept. Raises <see cref="ResetDone"/>.
    /// </summary>
    /// <exception cref="IOException">A file could not be restored or deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">No write access to a file.</exception>
    public void Reset()
    {
        if (Apo is not null) ApoConfig.Restore(Apo);
        Startup.Set(enabled: false, minimized: false);
        File.Delete(_settingsPath);
        Log.Info("reset");
        ResetDone?.Invoke(this, EventArgs.Empty);
    }

    private void SaveAndApply()
    {
        Settings.Save(_settingsPath);
        Apply();
    }

    private string BuildOwnFile()
    {
        var preset = _preview ?? (Settings.Preset is { } name && Presets.Exists(name) ? Presets.Load(name) : null);
        var devices = Devices.Where(d => IsSelected(d.Id)).ToList();
        return ApoConfig.BuildOwnFile(preset, devices, Settings.Enabled);
    }
}

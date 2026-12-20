using Microsoft.VisualBasic.FileIO;

namespace ApoSwitcher.Presets;

/// <summary>
/// Keeps presets as APO parametric <c>.txt</c> files in one folder. The file name (without extension) is
/// the preset name, so presets can also be added or renamed in Explorer.
/// </summary>
public sealed class PresetStore
{
    private const int MaxNameLength = 100;

    /// <summary>Opens (and creates if needed) the preset folder.</summary>
    public PresetStore(string directory)
    {
        Folder = directory;
        Directory.CreateDirectory(directory);
    }

    public string Folder { get; }

    /// <summary>Preset names, sorted case-insensitively.</summary>
    public IReadOnlyList<string> ListNames() =>
        Directory.EnumerateFiles(Folder, "*.txt")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>When the preset's file was created in the folder.</summary>
    public DateTime AddedAt(string name) => File.GetCreationTimeUtc(PathFor(name));

    public bool Exists(string name) => File.Exists(PathFor(name));

    /// <summary>Loads and validates a preset.</summary>
    /// <exception cref="FileNotFoundException">No preset with that name.</exception>
    /// <exception cref="FormatException">The file is not a valid preset.</exception>
    public EqPreset Load(string name) => ApoFormat.Parse(name, File.ReadAllText(PathFor(name)));

    /// <summary>Saves a preset under a free name derived from its own name.</summary>
    /// <returns>The name it was saved as (gets " (2)", " (3)", ... if the name was taken).</returns>
    public string SaveAsNew(EqPreset preset)
    {
        var baseName = SanitizeName(preset.Name);
        var name = baseName;
        for (int i = 2; Exists(name); i++)
            name = $"{baseName} ({i})";
        File.WriteAllText(PathFor(name), ApoFormat.Serialize(preset with { Name = name }));
        return name;
    }

    /// <summary>Overwrites an existing preset. The old file goes to the Recycle Bin and its date added is kept.</summary>
    public void Replace(EqPreset preset)
    {
        var path = PathFor(preset.Name);
        var added = File.GetCreationTimeUtc(path);
        // Written first, so a full disk cannot leave the user without either version.
        var temp = path + ".tmp";
        File.WriteAllText(temp, ApoFormat.Serialize(preset));
        Delete(preset.Name);
        File.Move(temp, path);
        File.SetCreationTimeUtc(path, added);
    }

    /// <summary>Moves a preset file to the Recycle Bin, so a mistaken delete can be undone.</summary>
    public void Delete(string name) =>
        FileSystem.DeleteFile(PathFor(name), UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);

    /// <summary>Turns any text into a usable file name: invalid characters removed, trimmed, length-capped.</summary>
    public static string SanitizeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim().TrimStart('.').Trim();
        if (cleaned.Length > MaxNameLength) cleaned = cleaned[..MaxNameLength].TrimEnd();
        return cleaned.Length == 0 ? "Preset" : cleaned;
    }

    private string PathFor(string name) => Path.Combine(Folder, SanitizeName(name) + ".txt");
}

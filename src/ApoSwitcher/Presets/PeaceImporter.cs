using System.Globalization;

namespace ApoSwitcher.Presets;

/// <summary>
/// Converts Peace (<c>.peace</c>) preset files into presets. A Peace file is INI-style:
/// <c>[General] PreAmp</c>, then per band <c>[Frequencies] FrequencyN</c>, <c>[Gains] GainN</c>,
/// <c>[Qualities] QualityN</c>, and an optional numeric type code in <c>[Filters] FilterN</c>.
/// All bands are imported as applying to all channels.
/// </summary>
public static class PeaceImporter
{
    // Peace's numeric filter type codes. Bands without a code are peaking filters. Only codes confirmed
    // from real Peace presets are mapped; unknown codes are rejected rather than guessed, because a wrong
    // guess would silently produce a different sound.
    private static readonly Dictionary<int, FilterType> TypeCodes = new()
    {
        [14] = FilterType.LSC,
        [15] = FilterType.HSC,
    };

    /// <summary>Parses the text of a .peace file.</summary>
    /// <param name="name">Name to give the preset.</param>
    /// <param name="text">File contents.</param>
    /// <exception cref="FormatException">The file is not a Peace preset, or a band is incomplete, invalid or uses an unknown filter type.</exception>
    public static EqPreset Parse(string name, string text)
    {
        var ini = ParseIni(text);
        if (!ini.TryGetValue("Frequencies", out var frequencies) || frequencies.Count == 0)
            throw new FormatException("Not a Peace preset: it has no [Frequencies] section.");

        double preamp = ini.TryGetValue("General", out var general) && general.TryGetValue("PreAmp", out var pa)
            ? Number(pa, "PreAmp")
            : 0;

        var bands = frequencies.Keys
            .Select(key => BandNumber(key, "Frequency"))
            .OrderBy(n => n)
            .ToList();

        var filters = new List<EqFilter>();
        foreach (int n in bands)
        {
            try
            {
                double fc = Number(frequencies["Frequency" + n], "frequency");
                double gain = Number(Required(ini, "Gains", "Gain" + n), "gain");
                double q = Number(Required(ini, "Qualities", "Quality" + n), "Q");

                var type = FilterType.PK;
                if (ini.TryGetValue("Filters", out var types) && types.TryGetValue("Filter" + n, out var codeText))
                {
                    if (!int.TryParse(codeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code) ||
                        !TypeCodes.TryGetValue(code, out type))
                        throw new FormatException($"filter type code \"{codeText}\" is not supported.");
                }

                filters.Add(EqFilter.Create(true, type, fc, gain, q));
            }
            catch (FormatException ex)
            {
                throw new FormatException($"Band {n}: {ex.Message}", ex);
            }
        }

        return EqPreset.Create(name, preamp, filters);
    }

    private static string Required(Dictionary<string, Dictionary<string, string>> ini, string section, string key) =>
        ini.TryGetValue(section, out var s) && s.TryGetValue(key, out var v)
            ? v
            : throw new FormatException($"[{section}] {key} is missing.");

    private static int BandNumber(string key, string prefix) =>
        key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(key.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            ? n
            : throw new FormatException($"Unexpected key \"{key}\" in [Frequencies].");

    private static double Number(string text, string what) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
            ? v
            : throw new FormatException($"{what} \"{text}\" is not a number.");

    private static Dictionary<string, Dictionary<string, string>> ParseIni(string text)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
                continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                var section = line[1..^1].Trim();
                if (!result.TryGetValue(section, out current))
                    result[section] = current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq > 0 && current is not null)
                current[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return result;
    }
}

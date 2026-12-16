using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ApoSwitcher.Presets;

/// <summary>
/// Reads and writes presets in Equalizer APO's parametric format, the same format AutoEq publishes as
/// <c>... ParametricEQ.txt</c>:
/// <code>
/// Preamp: -6.6 dB
/// Filter 1: ON LSC Fc 105 Hz Gain 7.5 dB Q 0.70
/// Filter 2: ON PK Fc 4308 Hz Gain 4.8 dB Q 0.51
/// </code>
/// Parsing is a strict whitelist: only Preamp and Filter lines are accepted. Any other APO command
/// (Include, Copy, Convolution, Device, ...) is rejected, so a downloaded file can never make
/// Equalizer APO load or run anything beyond plain filters.
/// </summary>
public static partial class ApoFormat
{
    [GeneratedRegex(@"^Preamp:\s*(?<v>[-+]?\d+(?:\.\d+)?)\s*dB$", RegexOptions.IgnoreCase)]
    private static partial Regex PreampLine();

    [GeneratedRegex(
        @"^Filter(?:\s*\d+)?:\s*(?<on>ON|OFF)\s+(?<type>[A-Za-z]+)\s+Fc\s+(?<fc>\d+(?:\.\d+)?)\s*Hz" +
        @"(?:\s+Gain\s+(?<gain>[-+]?\d+(?:\.\d+)?)\s*dB)?(?:\s+Q\s+(?<q>\d+(?:\.\d+)?))?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex FilterLine();

    /// <summary>Parses APO parametric text into a validated preset.</summary>
    /// <param name="name">Name to give the preset.</param>
    /// <param name="text">File contents.</param>
    /// <exception cref="FormatException">A line is not a supported Preamp/Filter line, or a value is invalid. The message names the line.</exception>
    public static EqPreset Parse(string name, string text)
    {
        double preamp = 0;
        bool sawPreamp = false;
        var filters = new List<EqFilter>();
        var lines = text.Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            try
            {
                var preampMatch = PreampLine().Match(line);
                if (preampMatch.Success)
                {
                    if (sawPreamp)
                        throw new FormatException("Preamp appears more than once.");
                    preamp = Number(preampMatch, "v");
                    sawPreamp = true;
                    continue;
                }

                var m = FilterLine().Match(line);
                if (!m.Success)
                    throw new FormatException($"not a supported Preamp or Filter line: \"{Shorten(line)}\"");

                var typeText = m.Groups["type"].Value.ToUpperInvariant();
                if (!Enum.TryParse<FilterType>(typeText, out var type) || !Enum.IsDefined(type))
                    throw new FormatException($"unsupported filter type \"{typeText}\".");

                filters.Add(EqFilter.Create(
                    enabled: m.Groups["on"].Value.Equals("ON", StringComparison.OrdinalIgnoreCase),
                    type: type,
                    frequency: Number(m, "fc"),
                    gain: m.Groups["gain"].Success ? Number(m, "gain") : null,
                    q: m.Groups["q"].Success ? Number(m, "q") : null));
            }
            catch (FormatException ex)
            {
                throw new FormatException($"Line {i + 1}: {ex.Message}", ex);
            }
        }

        return EqPreset.Create(name, preamp, filters);
    }

    /// <summary>Writes a preset as APO parametric text (Preamp line, then numbered Filter lines).</summary>
    public static string Serialize(EqPreset preset)
    {
        var sb = new StringBuilder();
        sb.Append("Preamp: ").Append(Num(preset.Preamp)).Append(" dB\n");
        for (int i = 0; i < preset.Filters.Count; i++)
            sb.Append(FormatFilter(i + 1, preset.Filters[i])).Append('\n');
        return sb.ToString();
    }

    /// <summary>Formats one filter as an APO <c>Filter N:</c> line.</summary>
    public static string FormatFilter(int index, EqFilter f)
    {
        var sb = new StringBuilder()
            .Append("Filter ").Append(index).Append(": ")
            .Append(f.Enabled ? "ON" : "OFF").Append(' ')
            .Append(f.Type).Append(" Fc ").Append(Num(f.Frequency)).Append(" Hz");
        if (f.Gain is { } g) sb.Append(" Gain ").Append(Num(g)).Append(" dB");
        if (f.Q is { } q) sb.Append(" Q ").Append(Num(q));
        return sb.ToString();
    }

    internal static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static double Number(Match m, string group) =>
        double.Parse(m.Groups[group].Value, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static string Shorten(string s) => s.Length <= 60 ? s : s[..57] + "...";
}

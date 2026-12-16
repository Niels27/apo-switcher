using ApoSwitcher.Presets;

namespace ApoSwitcher.Tests;

public class ApoFormatTests
{
    // Verbatim from AutoEq: results/oratory1990/over-ear/Audio-Technica ATH-R70x/... ParametricEQ.txt (first lines).
    private const string AutoEqR70x =
        "Preamp: -6.6 dB\r\n" +
        "Filter 1: ON LSC Fc 105 Hz Gain 7.5 dB Q 0.70\r\n" +
        "Filter 2: ON PK Fc 4308 Hz Gain 4.8 dB Q 0.51\r\n" +
        "Filter 3: ON PK Fc 93 Hz Gain -4.4 dB Q 0.43\r\n" +
        "Filter 6: ON HSC Fc 10000 Hz Gain -1.5 dB Q 0.70\r\n";

    [Fact]
    public void Parses_AutoEq_file()
    {
        var p = ApoFormat.Parse("R70x", AutoEqR70x);

        Assert.Equal(-6.6, p.Preamp);
        Assert.Equal(4, p.Filters.Count);
        Assert.Equal(new EqFilter(true, FilterType.LSC, 105, 7.5, 0.7), p.Filters[0]);
        Assert.Equal(new EqFilter(true, FilterType.PK, 93, -4.4, 0.43), p.Filters[2]);
        Assert.Equal(FilterType.HSC, p.Filters[3].Type);
    }

    [Fact]
    public void Serialize_then_parse_round_trips()
    {
        var original = ApoFormat.Parse("R70x", AutoEqR70x);
        var again = ApoFormat.Parse("R70x", ApoFormat.Serialize(original));

        Assert.Equal(original.Preamp, again.Preamp);
        Assert.Equal(original.Filters, again.Filters);
    }

    [Fact]
    public void Serializes_in_APO_syntax()
    {
        var p = new EqPreset("x", -6.3, new[] { new EqFilter(true, FilterType.PK, 52, -1.4, 1.48), new EqFilter(false, FilterType.LP, 20000, null, null) });

        Assert.Equal("Preamp: -6.3 dB\nFilter 1: ON PK Fc 52 Hz Gain -1.4 dB Q 1.48\nFilter 2: OFF LP Fc 20000 Hz\n", ApoFormat.Serialize(p));
    }

    [Theory]
    [InlineData("Include: evil.txt")]
    [InlineData("Convolution: impulse.wav")]
    [InlineData("Device: all")]
    [InlineData("Filter 1: ON LS 12dB Fc 100 Hz Gain 3 dB")]
    public void Rejects_anything_but_plain_filters(string line)
    {
        var ex = Assert.Throws<FormatException>(() => ApoFormat.Parse("x", "Preamp: -3 dB\n" + line + "\n"));
        Assert.StartsWith("Line 2:", ex.Message);
    }

    [Theory]
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 3 dB")]          // PK needs Q
    [InlineData("Filter 1: ON PK Fc 100 Hz Q 1")]                // PK needs gain
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 99 dB Q 1")]     // gain out of range
    [InlineData("Filter 1: ON PK Fc 90000 Hz Gain 3 dB Q 1")]    // frequency out of range
    [InlineData("Filter 1: ON LP Fc 100 Hz Q 1")]                // LP takes no Q
    public void Rejects_invalid_filter_parameters(string line) =>
        Assert.Throws<FormatException>(() => ApoFormat.Parse("x", line));

    [Fact]
    public void Rejects_file_without_filters() =>
        Assert.Throws<FormatException>(() => ApoFormat.Parse("x", "Preamp: -3 dB\n# just a comment\n"));
}

public class PeaceImporterTests
{
    // Structure of the user's ".ATH-R70x oratory1990.peace" (trimmed to 3 bands).
    private const string PeaceFile = """
        [General]
        Device=Speakers, FiiO K7
        PreAmp=-6.6
        [Speakers]
        SpeakerId0=0
        SpeakerTargets0=all
        [Frequencies]
        Frequency1=34
        Frequency2=105
        Frequency10=10000
        [Gains]
        Gain1=0.7
        Gain2=7.5
        Gain10=-1.5
        [Qualities]
        Quality1=3.6
        Quality2=0.7
        Quality10=0.7
        [Filters]
        Filter2=14
        Filter10=15
        """;

    [Fact]
    public void Converts_bands_and_filter_type_codes()
    {
        var p = PeaceImporter.Parse("R70x", PeaceFile);

        Assert.Equal(-6.6, p.Preamp);
        Assert.Equal(new[]
        {
            new EqFilter(true, FilterType.PK, 34, 0.7, 3.6),
            new EqFilter(true, FilterType.LSC, 105, 7.5, 0.7),
            new EqFilter(true, FilterType.HSC, 10000, -1.5, 0.7),
        }, p.Filters);
    }

    [Fact]
    public void Rejects_unknown_filter_type_code()
    {
        var ex = Assert.Throws<FormatException>(() => PeaceImporter.Parse("x", PeaceFile.Replace("Filter10=15", "Filter10=3")));
        Assert.Contains("Band 10", ex.Message);
    }

    [Fact]
    public void Rejects_band_without_gain()
    {
        var ex = Assert.Throws<FormatException>(() => PeaceImporter.Parse("x", PeaceFile.Replace("Gain2=7.5", "")));
        Assert.Contains("Gain2", ex.Message);
    }

    [Fact]
    public void Rejects_non_peace_file() =>
        Assert.Throws<FormatException>(() => PeaceImporter.Parse("x", "hello"));
}

public class EqResponseTests
{
    [Fact]
    public void Peak_has_its_gain_at_center_and_none_far_away()
    {
        var pk = new EqFilter(true, FilterType.PK, 1000, 6, 1.0);

        Assert.Equal(6, EqResponse.GainDb(pk, 1000), 2);
        Assert.Equal(0, EqResponse.GainDb(pk, 20), 1);
    }

    [Fact]
    public void Shelves_reach_their_gain_on_their_side()
    {
        Assert.Equal(7.5, EqResponse.GainDb(new EqFilter(true, FilterType.LSC, 105, 7.5, 0.7), 20), 1);
        Assert.Equal(-1.5, EqResponse.GainDb(new EqFilter(true, FilterType.HSC, 10000, -1.5, 0.7), 20000), 1);
    }

    [Fact]
    public void High_pass_is_3dB_down_at_cutoff()
    {
        Assert.Equal(-3, EqResponse.GainDb(new EqFilter(true, FilterType.HP, 100, null, null), 100), 1);
    }

    [Fact]
    public void Preset_sums_enabled_filters_only()
    {
        var preset = new EqPreset("x", -6, new[]
        {
            new EqFilter(true, FilterType.PK, 1000, 3, 1.0),
            new EqFilter(true, FilterType.PK, 1000, 2, 1.0),
            new EqFilter(false, FilterType.PK, 1000, 10, 1.0),
        });

        Assert.Equal(5, EqResponse.GainDb(preset, 1000), 2);
    }
}

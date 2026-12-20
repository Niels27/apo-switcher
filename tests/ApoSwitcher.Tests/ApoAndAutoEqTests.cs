using ApoSwitcher.Apo;
using ApoSwitcher.Online;
using ApoSwitcher.Presets;

namespace ApoSwitcher.Tests;

public class AutoEqClientTests
{
    private const string Index = """
        # Index
        This is a list of all equalization profiles.

        - [Audio-Technica ATH-R70x](./oratory1990/over-ear/Audio-Technica%20ATH-R70x) by oratory1990
        - [Audio-Technica ATH-R70x](./crinacle/GRAS%2043AG-7%20over-ear/Audio-Technica%20ATH-R70x) by crinacle on GRAS 43AG-7
        - [1MORE Aero (ANC Off)](./HypetheSonics/GRAS%20RA0045%20in-ear/1MORE%20Aero%20(ANC%20Off)) by HypetheSonics on GRAS RA0045
        - [Sennheiser HD 650](./oratory1990/over-ear/Sennheiser%20HD%20650) by oratory1990
        - [Evil](./../../etc/passwd) by nobody
        """;

    [Fact]
    public void Parses_entries_with_rig_and_parentheses_and_skips_unsafe_paths()
    {
        var entries = AutoEqClient.ParseIndex(Index);

        Assert.Equal(4, entries.Count);
        Assert.Equal(new AutoEqEntry("Audio-Technica ATH-R70x", "crinacle", "GRAS 43AG-7",
            "crinacle/GRAS%2043AG-7%20over-ear/Audio-Technica%20ATH-R70x"), entries[1]);
        Assert.Equal("HypetheSonics/GRAS%20RA0045%20in-ear/1MORE%20Aero%20(ANC%20Off)", entries[2].RelativePath);
        Assert.Null(entries[0].Rig);
    }

    [Fact]
    public void Builds_parametric_eq_url()
    {
        var entry = AutoEqClient.ParseIndex(Index)[0];

        Assert.Equal(
            "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/oratory1990/over-ear/Audio-Technica%20ATH-R70x/Audio-Technica%20ATH-R70x%20ParametricEQ.txt",
            AutoEqClient.ParametricEqUri(entry).AbsoluteUri);
    }

    [Fact]
    public void Filter_matches_all_words_and_keeps_index_order()
    {
        var entries = AutoEqClient.ParseIndex(Index);

        var results = AutoEqClient.Filter(entries, "r70x").ToList();

        Assert.Equal(2, results.Count);
        Assert.Equal(entries.Where(e => e.Name.Contains("R70x")), results);
        Assert.Single(AutoEqClient.Filter(entries, "hd 650"));
        Assert.Single(AutoEqClient.Filter(entries, "650 oratory1990"));
        Assert.Empty(AutoEqClient.Filter(entries, "hd 600"));
        Assert.Equal(entries, AutoEqClient.Filter(entries, "  "));
    }
}

public class ApoConfigTests : IDisposable
{
    private static readonly AudioDevice K7 = new("{da7a9ba9-dc60-4207-8193-93c9c18d3805}", "FiiO K7", "Speakers", 1, true, false);
    private static readonly EqPreset Preset = new("R70x", -6.6, new[] { new EqFilter(true, FilterType.LSC, 105, 7.5, 0.7) });

    private readonly string _dir = Directory.CreateTempSubdirectory("aposwitcher-test").FullName;
    private ApoInstall Apo => new(_dir, _dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Own_file_targets_selected_devices_like_Peace_does()
    {
        var text = ApoConfig.BuildOwnFile(Preset, new[] { K7 }, enabled: true);

        Assert.Contains("Device: FiiO K7 Speakers {da7a9ba9-dc60-4207-8193-93c9c18d3805}\n", text);
        Assert.Contains("Channel: all\nPreamp: -6.6 dB\nFilter 1: ON LSC Fc 105 Hz Gain 7.5 dB Q 0.7\n", text);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void Own_file_has_no_filters_when_off_or_nothing_selected(bool enabled, bool hasPreset, bool hasDevice)
    {
        var text = ApoConfig.BuildOwnFile(hasPreset ? Preset : null, hasDevice ? new[] { K7 } : Array.Empty<AudioDevice>(), enabled);

        Assert.DoesNotContain("Filter", text);
        Assert.DoesNotContain("Device:", text);
    }

    [Fact]
    public void Write_points_config_txt_at_own_file_and_backs_up_the_old_one_once()
    {
        File.WriteAllText(Apo.ConfigFile, "Include: peace.txt\n");

        ApoConfig.Write(Apo, "content-1");
        File.WriteAllText(Apo.ConfigFile, "Include: something-else.txt\n"); // another program takes over
        Assert.False(ApoConfig.IsIncluded(Apo));
        ApoConfig.Write(Apo, "content-2");

        Assert.True(ApoConfig.IsIncluded(Apo));
        Assert.True(ApoConfig.OwnFileMatches(Apo, "content-2"));
        Assert.Equal("Include: peace.txt\n", File.ReadAllText(Apo.ConfigFile + ".before-aposwitcher"));
    }

    [Fact]
    public void Restore_puts_the_original_config_back_and_removes_own_files()
    {
        File.WriteAllText(Apo.ConfigFile, "Include: peace.txt\n");
        ApoConfig.Write(Apo, "content");

        ApoConfig.Restore(Apo);

        Assert.Equal("Include: peace.txt\n", File.ReadAllText(Apo.ConfigFile));
        Assert.False(File.Exists(Apo.OwnFile));
        Assert.False(File.Exists(Apo.ConfigFile + ".before-aposwitcher"));
    }

    [Fact]
    public void Restore_without_backup_empties_our_include()
    {
        ApoConfig.Write(Apo, "content");

        ApoConfig.Restore(Apo);

        Assert.Equal("", File.ReadAllText(Apo.ConfigFile));
    }
}

public class HealthCheckTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aposwitcher-test").FullName;
    private ApoInstall Apo => new(_dir, _dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private HealthReport RunWith(params AudioDevice[] devices)
    {
        File.WriteAllText(Apo.EngineDll, "");
        ApoConfig.Write(Apo, "expected");
        return HealthCheck.Run(Apo, devices, new[] { "{a}" }, enabled: true, expectedOwnFile: "expected");
    }

    [Fact]
    public void Healthy_when_configured_and_apo_on_device() =>
        Assert.True(RunWith(new AudioDevice("{a}", "DAC", "Speakers", 1, true, false)).Healthy);

    [Fact]
    public void Unplugged_device_is_not_a_problem() =>
        Assert.True(RunWith(new AudioDevice("{a}", "DAC", "Speakers", 8, false, false)).Healthy);

    [Fact]
    public void Detects_apo_removed_from_device_by_windows() =>
        Assert.Contains("not set up", Assert.Single(RunWith(new AudioDevice("{a}", "DAC", "Speakers", 1, false, false)).Problems));

    [Fact]
    public void Detects_apo_set_up_but_not_loaded_until_restart() =>
        Assert.Contains("Restart Windows", Assert.Single(RunWith(new AudioDevice("{a}", "DAC", "Speakers", 1, true, false, RestartPending: true)).Problems));

    [Fact]
    public void Detects_enhancements_turned_off() =>
        Assert.Contains("enhancements", Assert.Single(RunWith(new AudioDevice("{a}", "DAC", "Speakers", 1, true, true)).Problems));

    [Fact]
    public void Detects_device_recreated_under_new_id() =>
        Assert.Contains("no longer exists", Assert.Single(RunWith(new AudioDevice("{b}", "DAC", "Speakers", 1, true, false)).Problems));

    [Fact]
    public void Detects_config_changed_by_another_program()
    {
        RunWith(new AudioDevice("{a}", "DAC", "Speakers", 1, true, false));
        File.WriteAllText(Apo.ConfigFile, "Include: peace.txt\n");

        var report = HealthCheck.Run(Apo, new[] { new AudioDevice("{a}", "DAC", "Speakers", 1, true, false) }, new[] { "{a}" }, true, "expected");

        Assert.Contains("Another program", Assert.Single(report.Problems));
        Assert.True(report.ConfigChanged);
    }

    [Fact]
    public void Detects_apo_not_installed() =>
        Assert.Contains("not installed", Assert.Single(HealthCheck.Run(null, Array.Empty<AudioDevice>(), Array.Empty<string>(), true, "").Problems));
}

public class AudioDevicesTests
{
    [Fact]
    public void Default_playback_device_is_a_guid_or_unknown()
    {
        // Machines without audio devices (such as CI runners) have no default device.
        var id = AudioDevices.DefaultPlaybackId();
        Assert.True(id is null || Guid.TryParse(id, out _), $"Unexpected id: {id}");
    }
}

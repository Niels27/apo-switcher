using ApoSwitcher.Presets;

namespace ApoSwitcher.Tests;

public class PresetDraftTests
{
    private static PresetDraft Create() => new(ApoFormat.Parse("R70x",
        "Preamp: -6.6 dB\nFilter 1: ON LSC Fc 105 Hz Gain 7.5 dB Q 0.7\nFilter 2: ON PK Fc 93 Hz Gain -4.4 dB Q 0.43\n" +
        "Filter 3: ON PK Fc 4308 Hz Gain 4.8 dB Q 0.51\nFilter 4: ON HSC Fc 10000 Hz Gain -1.5 dB Q 0.7\n"));

    [Theory]
    [InlineData(0, 60, -3)]  // Peak overlapping the shelf
    [InlineData(1, 120, 5)]  // Low shelf
    [InlineData(3, 9000, 2)] // High shelf
    public void Moving_a_band_puts_the_curve_at_the_pointer(int band, double hz, double db)
    {
        var draft = Create();
        draft.Select(band);
        draft.MoveTo(hz, db);
        Assert.Equal(hz, draft.SelectedBand.Frequency);
        Assert.Equal(db, EqResponse.GainDb(draft.Current, hz), tolerance: 0.06);
    }

    [Fact]
    public void Auto_preamp_prevents_clipping_after_a_boost()
    {
        var draft = Create();
        draft.SetAutoPreamp(true);
        draft.MoveTo(105, 12);
        Assert.True(draft.Current.Preamp + EqResponse.PeakDb(draft.Current) <= 0.001);
        Assert.Equal(0, draft.ClippingDb);
        draft.SetAutoPreamp(false);
        draft.SetPreamp(0);
        Assert.True(draft.ClippingDb > 10);
    }

    [Fact]
    public void Undo_restores_every_step()
    {
        var draft = Create();
        var auto = draft.AutoPreamp;
        draft.Checkpoint();
        draft.Add(1000, 6);
        Assert.Equal(6, EqResponse.GainDb(draft.Current, 1000), tolerance: 0.06);
        draft.Checkpoint();
        draft.SetAutoPreamp(!draft.AutoPreamp);
        draft.RemoveSelected();
        draft.Undo();
        Assert.Equal(auto, draft.AutoPreamp);
        Assert.Equal(5, draft.Current.Filters.Count);
        draft.Undo();
        Assert.False(draft.IsChanged);
        Assert.False(draft.CanUndo);
    }

    [Fact]
    public void Changing_the_type_keeps_only_the_values_it_has()
    {
        var draft = Create();
        draft.Select(1);
        draft.SetType(FilterType.HPQ);
        Assert.Equal(new EqFilter(true, FilterType.HPQ, 105, null, 0.7), draft.SelectedBand);
        draft.SetType(FilterType.PK);
        Assert.Equal(0, draft.SelectedBand.Gain);
    }

    [Fact]
    public void The_last_band_cannot_be_removed()
    {
        var draft = new PresetDraft(ApoFormat.Parse("x", "Filter 1: ON PK Fc 100 Hz Gain 1 dB Q 1"));
        draft.RemoveSelected();
        Assert.Single(draft.Current.Filters);
    }
}

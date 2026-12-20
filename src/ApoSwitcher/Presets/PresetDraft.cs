namespace ApoSwitcher.Presets;

/// <summary>
/// A preset being edited: the current values, the selected band and undo. It holds no files and no UI;
/// every change raises <see cref="Changed"/>.
/// </summary>
public sealed class PresetDraft
{
    private const double MinHz = 20, MaxHz = 20_000, MaxGain = 30, MinQ = 0.1, MaxQ = 20, NewBandQ = 1;

    private readonly Stack<(EqPreset Preset, bool AutoPreamp)> _undo = new();

    public PresetDraft(EqPreset original)
    {
        Original = Current = ByFrequency(original);
        AutoPreamp = FitsAutoPreamp(original);
    }

    public EqPreset Original { get; }
    public EqPreset Current { get; private set; }

    /// <summary>Index of the band the keyboard and the value fields act on.</summary>
    public int Selected { get; private set; }

    /// <summary>Keep the preamp just low enough that no boost can clip.</summary>
    public bool AutoPreamp { get; private set; }

    public EqFilter SelectedBand => Current.Filters[Selected];
    public bool CanUndo => _undo.Count > 0;
    public bool CanRemove => Current.Filters.Count > 1;
    public bool CanAdd => Current.Filters.Count < EqPreset.MaxFilters;
    public bool IsChanged => Current.Preamp != Original.Preamp || !Current.Filters.SequenceEqual(Original.Filters);

    /// <summary>How far the loudest boost goes over full scale in dB; 0 when the preset cannot clip.</summary>
    public double ClippingDb => Math.Max(0, Math.Round(Current.Preamp - SafePreamp(Current), 1));

    public event EventHandler? Changed;

    /// <summary>The highest preamp, in steps of 0.1 dB, at which the preset's boosts stay below full scale.</summary>
    public static double SafePreamp(EqPreset preset)
    {
        var boost = Math.Ceiling(Math.Round(EqResponse.PeakDb(preset), 3) * 10) / 10;
        return boost <= 0 ? 0 : Math.Max(-60, -boost);
    }

    /// <summary>Remembers the current values for <see cref="Undo"/>. Call once before each edit or drag.</summary>
    public void Checkpoint() => _undo.Push((Current, AutoPreamp));

    public void Undo()
    {
        if (!_undo.TryPop(out var previous)) return;
        (Current, AutoPreamp) = previous;
        Selected = Math.Min(Selected, Current.Filters.Count - 1);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Select(int index)
    {
        if (index < 0 || index >= Current.Filters.Count || index == Selected) return;
        Selected = index;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Moves the selected band to <paramref name="hz"/> and gives it the gain that puts the total curve at
    /// <paramref name="db"/> there, so a dot on the curve stays under the pointer. Filters without a gain only move sideways.
    /// </summary>
    public void MoveTo(double hz, double db)
    {
        var band = SelectedBand with { Frequency = RoundHz(hz), Enabled = true };
        if (band.Gain is not null)
        {
            var others = Current.Filters.Where((f, i) => i != Selected && f.Enabled).Sum(f => EqResponse.GainDb(f, band.Frequency));
            // At its own frequency a peak reaches its full gain and a shelf exactly half of it.
            var share = band.Type == FilterType.PK ? 1 : 0.5;
            band = band with { Gain = RoundGain((db - others) / share) };
        }
        SetBand(band);
    }

    /// <summary>Makes the selected band narrower (or wider when negative) by <paramref name="steps"/> steps of about 10%.</summary>
    public void ScaleQ(double steps)
    {
        if (SelectedBand.Q is { } q)
            SetBand(SelectedBand with { Q = Math.Round(Math.Clamp(q * Math.Pow(1.1, steps), MinQ, MaxQ), 2) });
    }

    /// <summary>Changes the selected band's type, keeping the values the new type also has.</summary>
    public void SetType(FilterType type)
    {
        double? gain = type is FilterType.PK or FilterType.LSC or FilterType.HSC ? SelectedBand.Gain ?? 0 : null;
        double? q = type is FilterType.LP or FilterType.HP ? null : SelectedBand.Q ?? 0.71;
        SetBand(SelectedBand with { Type = type, Gain = gain, Q = q });
    }

    /// <summary>Replaces the selected band.</summary>
    /// <exception cref="FormatException">The values are out of range for the band's type.</exception>
    public void SetBand(EqFilter band)
    {
        var filters = Current.Filters.ToList();
        filters[Selected] = EqFilter.Create(band.Enabled, band.Type, band.Frequency, band.Gain, band.Q);
        SetFilters(filters);
    }

    /// <summary>Adds a peak that pulls the curve to <paramref name="db"/> at <paramref name="hz"/>, and selects it.</summary>
    public void Add(double hz, double db)
    {
        if (!CanAdd) return;
        hz = RoundHz(hz);
        var gain = RoundGain(db - EqResponse.GainDb(Current, hz));
        Selected = Current.Filters.Count;
        SetFilters([.. Current.Filters, EqFilter.Create(true, FilterType.PK, hz, gain, NewBandQ)]);
    }

    public void RemoveSelected()
    {
        if (!CanRemove) return;
        var filters = Current.Filters.ToList();
        filters.RemoveAt(Selected);
        Selected = Math.Min(Selected, filters.Count - 1);
        SetFilters(filters);
    }

    /// <summary>Takes over all values of another preset, keeping this one's name.</summary>
    public void Load(EqPreset source)
    {
        Selected = 0;
        AutoPreamp = FitsAutoPreamp(source);
        Current = ByFrequency(source) with { Name = Original.Name };
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetPreamp(double db)
    {
        Current = Current with { Preamp = db };
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetAutoPreamp(bool auto)
    {
        AutoPreamp = auto;
        SetFilters(Current.Filters);
    }

    private void SetFilters(IReadOnlyList<EqFilter> filters)
    {
        Current = Current with { Filters = filters };
        if (AutoPreamp) Current = Current with { Preamp = SafePreamp(Current) };
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Files list bands in any order, which does not change the sound. Left to right matches the curve.
    private static EqPreset ByFrequency(EqPreset preset) => preset with { Filters = preset.Filters.OrderBy(f => f.Frequency).ToList() };

    // Published presets round their preamp differently, so a small difference still counts as automatic.
    private static bool FitsAutoPreamp(EqPreset preset) => Math.Abs(preset.Preamp - SafePreamp(preset)) <= 1;

    private static double RoundHz(double hz) => Math.Clamp(hz < 1000 ? Math.Round(hz) : Math.Round(hz / 10) * 10, MinHz, MaxHz);

    private static double RoundGain(double db) => Math.Round(Math.Clamp(db, -MaxGain, MaxGain), 1);
}

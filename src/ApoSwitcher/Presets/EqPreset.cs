namespace ApoSwitcher.Presets;

/// <summary>
/// Filter types, named as Equalizer APO writes them. Only the types headphone correction presets
/// (AutoEq, oratory1990, Peace) use are supported; anything else is rejected on import.
/// </summary>
public enum FilterType
{
    /// <summary>Peaking: gain and Q required.</summary>
    PK,
    /// <summary>Low shelf: gain required, Q optional.</summary>
    LSC,
    /// <summary>High shelf: gain required, Q optional.</summary>
    HSC,
    /// <summary>Low-pass, fixed slope: no gain, no Q.</summary>
    LP,
    /// <summary>High-pass, fixed slope: no gain, no Q.</summary>
    HP,
    /// <summary>Low-pass with Q: Q required.</summary>
    LPQ,
    /// <summary>High-pass with Q: Q required.</summary>
    HPQ,
}

/// <summary>One biquad filter of a preset.</summary>
public sealed record EqFilter(bool Enabled, FilterType Type, double Frequency, double? Gain, double? Q)
{
    /// <summary>
    /// Creates a filter after checking that its parameters make sense for its type and fall in sane ranges.
    /// Presets come from files and the internet, so every filter passes through here before it can reach
    /// Equalizer APO.
    /// </summary>
    /// <exception cref="FormatException">A parameter is missing, not allowed for this type, or out of range.</exception>
    public static EqFilter Create(bool enabled, FilterType type, double frequency, double? gain, double? q)
    {
        if (!Enum.IsDefined(type))
            throw new FormatException($"Unsupported filter type {type}.");
        if (!double.IsFinite(frequency) || frequency < 1 || frequency > 48_000)
            throw new FormatException($"Frequency {frequency} Hz is outside 1-48000 Hz.");

        bool takesGain = type is FilterType.PK or FilterType.LSC or FilterType.HSC;
        if (takesGain && gain is null)
            throw new FormatException($"{type} filter at {frequency} Hz has no gain.");
        if (!takesGain && gain is not null)
            throw new FormatException($"{type} filter at {frequency} Hz cannot have a gain.");
        if (gain is { } g && (!double.IsFinite(g) || g < -30 || g > 30))
            throw new FormatException($"Gain {g} dB at {frequency} Hz is outside -30..+30 dB.");

        bool needsQ = type is FilterType.PK or FilterType.LPQ or FilterType.HPQ;
        bool forbidsQ = type is FilterType.LP or FilterType.HP;
        if (needsQ && q is null)
            throw new FormatException($"{type} filter at {frequency} Hz has no Q.");
        if (forbidsQ && q is not null)
            throw new FormatException($"{type} filter at {frequency} Hz cannot have a Q (use {type}Q).");
        if (q is { } qv && (!double.IsFinite(qv) || qv < 0.01 || qv > 100))
            throw new FormatException($"Q {qv} at {frequency} Hz is outside 0.01-100.");

        return new EqFilter(enabled, type, frequency, gain, q);
    }
}

/// <summary>A named EQ preset: a preamp (negative, to prevent clipping from boosts) and a list of filters.</summary>
public sealed record EqPreset(string Name, double Preamp, IReadOnlyList<EqFilter> Filters)
{
    public const int MaxFilters = 64;

    /// <summary>Validates the preset-level values; filters are validated by <see cref="EqFilter.Create"/>.</summary>
    /// <exception cref="FormatException">No filters, too many filters, or preamp out of range.</exception>
    public static EqPreset Create(string name, double preamp, IReadOnlyList<EqFilter> filters)
    {
        if (filters.Count == 0)
            throw new FormatException("The preset contains no filters.");
        if (filters.Count > MaxFilters)
            throw new FormatException($"The preset has {filters.Count} filters; at most {MaxFilters} are supported.");
        if (!double.IsFinite(preamp) || preamp < -60 || preamp > 30)
            throw new FormatException($"Preamp {preamp} dB is outside -60..+30 dB.");
        return new EqPreset(name, preamp, filters);
    }
}

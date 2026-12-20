using System.Numerics;

namespace ApoSwitcher.Presets;

/// <summary>
/// Frequency response of a preset, for drawing its curve. Uses the RBJ "Audio EQ Cookbook" biquads, the same
/// filter designs Equalizer APO uses, evaluated at 48 kHz.
/// </summary>
public static class EqResponse
{
    private const double SampleRate = 48_000;
    private const double DefaultQ = 0.7071; // Butterworth; APO's default for shelves and plain LP/HP.

    /// <summary>Total gain in dB of the preset's enabled filters at <paramref name="frequency"/> Hz, excluding the preamp.</summary>
    public static double GainDb(EqPreset preset, double frequency) =>
        preset.Filters.Where(f => f.Enabled).Sum(f => GainDb(f, frequency));

    /// <summary>The highest point of the preset's curve between 20 Hz and 20 kHz in dB, excluding the preamp.</summary>
    public static double PeakDb(EqPreset preset) =>
        Enumerable.Range(0, 400).Max(i => GainDb(preset, 20 * Math.Pow(1000, i / 399.0)));

    /// <summary>Gain in dB of one filter at <paramref name="frequency"/> Hz.</summary>
    public static double GainDb(EqFilter filter, double frequency)
    {
        var (b, a) = Coefficients(filter);
        var w = 2 * Math.PI * frequency / SampleRate;
        var z1 = Complex.FromPolarCoordinates(1, -w);
        var z2 = z1 * z1;
        var h = (b[0] + b[1] * z1 + b[2] * z2) / (a[0] + a[1] * z1 + a[2] * z2);
        return 20 * Math.Log10(Math.Max(h.Magnitude, 1e-9));
    }

    private static (double[] B, double[] A) Coefficients(EqFilter f)
    {
        // A filter at or above Nyquist cannot be represented at 48 kHz; pin it just below so the curve stays finite.
        var w0 = 2 * Math.PI * Math.Min(f.Frequency, SampleRate * 0.49) / SampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / (2 * (f.Q ?? DefaultQ));
        var a = Math.Pow(10, (f.Gain ?? 0) / 40);
        var sqrtA2Alpha = 2 * Math.Sqrt(a) * alpha;

        return f.Type switch
        {
            FilterType.PK => (
                new[] { 1 + alpha * a, -2 * cos, 1 - alpha * a },
                new[] { 1 + alpha / a, -2 * cos, 1 - alpha / a }),
            FilterType.LSC => (
                new[] { a * ((a + 1) - (a - 1) * cos + sqrtA2Alpha), 2 * a * ((a - 1) - (a + 1) * cos), a * ((a + 1) - (a - 1) * cos - sqrtA2Alpha) },
                new[] { (a + 1) + (a - 1) * cos + sqrtA2Alpha, -2 * ((a - 1) + (a + 1) * cos), (a + 1) + (a - 1) * cos - sqrtA2Alpha }),
            FilterType.HSC => (
                new[] { a * ((a + 1) + (a - 1) * cos + sqrtA2Alpha), -2 * a * ((a - 1) + (a + 1) * cos), a * ((a + 1) + (a - 1) * cos - sqrtA2Alpha) },
                new[] { (a + 1) - (a - 1) * cos + sqrtA2Alpha, 2 * ((a - 1) - (a + 1) * cos), (a + 1) - (a - 1) * cos - sqrtA2Alpha }),
            FilterType.LP or FilterType.LPQ => (
                new[] { (1 - cos) / 2, 1 - cos, (1 - cos) / 2 },
                new[] { 1 + alpha, -2 * cos, 1 - alpha }),
            FilterType.HP or FilterType.HPQ => (
                new[] { (1 + cos) / 2, -(1 + cos), (1 + cos) / 2 },
                new[] { 1 + alpha, -2 * cos, 1 - alpha }),
            _ => throw new ArgumentOutOfRangeException(nameof(f), f.Type, "Unknown filter type."),
        };
    }
}

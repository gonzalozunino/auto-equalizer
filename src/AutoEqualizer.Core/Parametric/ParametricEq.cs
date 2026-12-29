namespace AutoEqualizer.Core.Parametric;

/// <summary>
/// A chain of parametric filters, played on top of a preset's ten bands. Filters that overlap add up, so the peak
/// comes from the whole curve and never from the largest single gain.
/// </summary>
public sealed class ParametricEq
{
    public const int MaxFilters = 20;

    /// <summary>The curves differ slightly near the top of the range. The peak covers the usual rates.</summary>
    private static readonly int[] SampleRates = [44100, 48000, 96000];

    /// <summary>20 Hz to 20 kHz in steps of 1/48 of an octave.</summary>
    private static readonly double[] Grid =
        Enumerable.Range(0, 479).Select(i => 20 * Math.Pow(2, i / 48.0)).Append(20000).ToArray();

    public IReadOnlyList<PeqFilter> Filters { get; }

    public ParametricEq(IEnumerable<PeqFilter> filters)
    {
        Filters = Array.AsReadOnly(filters.ToArray());
        if (Filters.Count > MaxFilters) throw new ArgumentException($"Up to {MaxFilters} filters.", nameof(filters));
    }

    /// <summary>Gain of the whole chain at a frequency, in dB.</summary>
    public double ResponseDb(double hz, int sampleRate = 48000) => Filters.Sum(f => f.ResponseDb(hz, sampleRate));

    /// <summary>Highest point in dB of the filters plus the preset, or 0 if nothing is raised.</summary>
    public double PeakDb(EqPreset preset)
    {
        // A narrow filter can peak between two steps of the grid, and the bands have their corners at their centers.
        var points = Grid.Concat(Filters.Select(f => f.Fc)).Concat(EqBands.Frequencies.Select(hz => (double)hz)).ToArray();
        return Math.Max(0, SampleRates.Max(rate => points.Max(hz => ResponseDb(hz, rate) + BandsDb(preset, hz))));
    }

    /// <summary>
    /// The ten bands at any frequency, as Equalizer APO draws them: straight between bands on a logarithmic
    /// frequency scale, and level beyond the first and the last.
    /// </summary>
    internal static double BandsDb(EqPreset preset, double hz)
    {
        var bands = EqBands.Frequencies;
        if (hz <= bands[0]) return preset.Gains[0];
        for (var i = 1; i < bands.Count; i++)
        {
            if (hz > bands[i]) continue;
            var part = Math.Log(hz / bands[i - 1]) / Math.Log((double)bands[i] / bands[i - 1]);
            return preset.Gains[i - 1] + part * (preset.Gains[i] - preset.Gains[i - 1]);
        }
        return preset.Gains[^1];
    }
}

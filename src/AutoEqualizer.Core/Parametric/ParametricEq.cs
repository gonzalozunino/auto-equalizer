namespace AutoEqualizer.Core.Parametric;

/// <summary>
/// A chain of parametric filters, played on top of a preset's ten bands. Filters that overlap add up, so the peak
/// comes from the whole curve and never from the largest single gain.
/// </summary>
public sealed class ParametricEq
{
    public const int MaxFilters = 20;

    /// <summary>The curves differ near the top of the range, so the peak covers every usual rate.</summary>
    private static readonly int[] SampleRates = [44100, 48000, 88200, 96000, 176400, 192000];

    /// <summary>
    /// Where to look for the peak, as tan(π · frequency / sample rate), 96 steps per octave. On this scale a filter keeps
    /// its shape however close it is to half the sample rate, so no resonance is narrow enough to fall between two steps.
    /// From under 1 Hz to within a few Hz of half the sample rate. <see cref="PeakDb"/> adds the two ends.
    /// </summary>
    private static readonly double[] Grid = [.. Enumerable.Range(-17 * 96, 30 * 96 + 1).Select(i => Math.Pow(2, i / 96.0))];

    /// <summary>Points per octave band for <see cref="LoudnessEffect"/>. The narrowest filter spans several.</summary>
    private const int BandPoints = 96;

    public IReadOnlyList<PeqFilter> Filters { get; }

    public ParametricEq(IEnumerable<PeqFilter> filters)
    {
        Filters = Array.AsReadOnly(filters.ToArray());
        if (Filters.Count > MaxFilters) throw new ArgumentException($"Up to {MaxFilters} filters.", nameof(filters));
    }

    /// <summary>Without the filters that do nothing, such as a peak of 0 dB.</summary>
    private IEnumerable<PeqFilter> Active => Filters.Where(f => f.GainDb != 0 || f.Type is FilterType.LowPass or FilterType.HighPass);

    /// <summary>Gain of the whole chain at a frequency, in dB.</summary>
    public double ResponseDb(double hz, int sampleRate = 48000) => Filters.Sum(f => f.ResponseDb(hz, sampleRate));

    /// <summary>Gain in dB of the filters plus the preset at a frequency.</summary>
    public double ResponseDb(EqPreset preset, double hz) => BandsDb(preset, hz) + ResponseDb(hz);

    /// <summary>
    /// Highest point in dB of the filters plus the preset, or 0 if nothing is raised. It covers the whole digital
    /// spectrum: what nobody hears, below 20 Hz or above 20 kHz, clips too.
    /// </summary>
    public double PeakDb(EqPreset preset) => Math.Max(0, SampleRates.Max(rate => PeakDb(preset, rate)));

    private double PeakDb(EqPreset preset, int rate)
    {
        var filters = Active.Select(f => f.Coefficients(rate)).ToArray();
        double At(double t)
        {
            var phi = double.IsPositiveInfinity(t) ? 1 : t * t / (1 + t * t);
            var db = BandsDb(preset, Math.Atan(t) * rate / Math.PI);
            foreach (var filter in filters) db += PeqFilter.ResponseDb(filter, phi);
            return db;
        }

        // The bands have corners at their centers, where the search below can't be trusted to land.
        double[] points =
        [
            0, .. Grid.Concat(EqBands.Frequencies.Select(hz => (double)hz).Concat(Filters.Select(f => f.Fc))
                .Select(hz => Math.Tan(Math.PI * hz / rate))).Order(), double.PositiveInfinity,
        ];
        var levels = points.Select(At).ToArray();
        var peak = levels.Max();
        for (var i = 2; i < points.Length - 2; i++)
            if (levels[i] >= levels[i - 1] && levels[i] >= levels[i + 1])
                peak = Math.Max(peak, Math.Max(Climb(At, points[i - 1], points[i]), Climb(At, points[i], points[i + 1])));
        return peak;
    }

    /// <summary>Highest value between two points with at most one peak in between (golden-section search).</summary>
    private static double Climb(Func<double, double> at, double low, double high)
    {
        // Where the curve is flat every point is as high as the next, and there's nothing to climb.
        var middle = at((low + high) / 2);
        if (Math.Abs(middle - at(low)) < 1e-6 && Math.Abs(middle - at(high)) < 1e-6) return middle;

        const double ratio = 0.6180339887498949;
        double left = high - ratio * (high - low), right = low + ratio * (high - low);
        double atLeft = at(left), atRight = at(right);
        for (var i = 0; i < 12; i++)
        {
            if (atLeft > atRight)
            {
                (high, right, atRight) = (right, left, atLeft);
                atLeft = at(left = high - ratio * (high - low));
            }
            else
            {
                (low, left, atLeft) = (left, right, atRight);
                atRight = at(right = low + ratio * (high - low));
            }
        }
        return Math.Max(atLeft, atRight);
    }

    /// <summary>
    /// How many dB the filters add to the loudness of a preset, given the share of loudness in each band. The energy is
    /// added up across each octave: a narrow filter counts only for the part of the band that it touches.
    /// </summary>
    internal double LoudnessEffect(EqPreset preset, IReadOnlyList<double> share)
    {
        const int rate = 48000;
        var filters = Active.Select(f => f.Coefficients(rate)).ToArray();
        double before = 0, after = 0;
        for (var band = 0; band < EqBands.Count; band++)
            for (var i = 0; i < BandPoints; i++)
            {
                var hz = EqBands.Frequencies[band] * Math.Pow(2, (i + 0.5) / BandPoints - 0.5);
                var phi = Math.Pow(Math.Sin(Math.PI * hz / rate), 2);
                var db = BandsDb(preset, hz);
                before += share[band] * Math.Pow(10, db / 10);
                foreach (var filter in filters) db += PeqFilter.ResponseDb(filter, phi);
                after += share[band] * Math.Pow(10, db / 10);
            }
        return 10 * Math.Log10(after / before);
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

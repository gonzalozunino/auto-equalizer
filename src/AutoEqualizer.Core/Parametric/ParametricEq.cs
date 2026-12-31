using Biquad = (double B0, double B1, double B2, double A0, double A1, double A2);

namespace AutoEqualizer.Core.Parametric;

/// <summary>
/// A chain of parametric filters, played on top of a preset's ten bands. Filters that overlap add up, so the peak
/// comes from the whole curve and never from the largest single gain.
/// </summary>
public sealed class ParametricEq
{
    /// <summary>The correction of a pair of headphones plus the changes for one song.</summary>
    public const int MaxFilters = 24;

    /// <summary>The curves differ near the top of the range, so the peak covers every usual rate.</summary>
    private static readonly int[] SampleRates = [44100, 48000, 88200, 96000, 176400, 192000];

    /// <summary>
    /// Where to look for the peak, as tan(π · frequency / sample rate), 96 steps per octave. On this scale a filter keeps
    /// its shape however close it is to half the sample rate, so no resonance is narrow enough to fall between two steps.
    /// From under 1 Hz to within a few Hz of half the sample rate. <see cref="PeakDb"/> adds the two ends.
    /// </summary>
    private static readonly double[] Grid = [.. Enumerable.Range(-17 * 96, 30 * 96 + 1).Select(i => Math.Pow(2, i / 96.0))];

    /// <summary>Points per octave band for <see cref="LoudnessEffect"/>. The narrowest filter spans several.</summary>
    internal const int BandPoints = 96;

    /// <summary>What the filters add doesn't depend on the preset, and a glide asks for the peak at every step.</summary>
    private readonly Lazy<Curve[]> _curves;
    private readonly Lazy<double[]> _loudnessCurve;

    public IReadOnlyList<PeqFilter> Filters { get; }

    public ParametricEq(IEnumerable<PeqFilter> filters)
    {
        Filters = Array.AsReadOnly(filters.ToArray());
        if (Filters.Count > MaxFilters) throw new ArgumentException($"Up to {MaxFilters} filters.", nameof(filters));
        _curves = new(() => [.. SampleRates.Select(CurveAt)]);
        _loudnessCurve = new(LoudnessCurve);
    }

    /// <summary>The filters alone at one sample rate.</summary>
    /// <param name="Points">Where the peak is looked for, on the scale of <see cref="Grid"/>. Every odd one is halfway between its neighbors.</param>
    /// <param name="Bands">Where each point falls between the bands. See <see cref="Place"/>.</param>
    /// <param name="LevelsDb">What the filters add at each point.</param>
    private sealed record Curve(int Rate, Biquad[] Filters, double[] Points, (int Band, double Part)[] Bands, double[] LevelsDb)
    {
        public double Hz(double t) => Math.Atan(t) * Rate / Math.PI;

        public double Db(double t)
        {
            var phi = double.IsPositiveInfinity(t) ? 1 : t * t / (1 + t * t);
            var db = 0.0;
            foreach (var filter in Filters) db += PeqFilter.ResponseDb(filter, phi);
            return db;
        }
    }

    private Curve CurveAt(int rate)
    {
        // The bands have corners at their centers, where the search for the peak can't be trusted to land.
        double[] corners =
        [
            0, .. Grid.Concat(EqBands.Frequencies.Select(hz => (double)hz).Concat(Filters.Select(f => f.Fc))
                .Select(hz => Math.Tan(Math.PI * hz / rate))).Order(), double.PositiveInfinity,
        ];
        var points = new double[2 * corners.Length - 1];
        for (var i = 0; i < points.Length; i++) points[i] = i % 2 == 0 ? corners[i / 2] : (corners[i / 2] + corners[i / 2 + 1]) / 2;
        var curve = new Curve(rate, [.. Active.Select(f => f.Coefficients(rate))], points, [], []);
        return curve with { Bands = [.. points.Select(t => Place(curve.Hz(t)))], LevelsDb = [.. points.Select(curve.Db)] };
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
    public double PeakDb(EqPreset preset) => Math.Max(0, _curves.Value.Max(curve => PeakDb(preset, curve)));

    private static double PeakDb(EqPreset preset, Curve curve)
    {
        double At(double t) => BandsDb(preset, curve.Hz(t)) + curve.Db(t);
        var points = curve.Points;
        var levels = new double[points.Length];
        for (var i = 0; i < levels.Length; i++) levels[i] = BandsDb(preset, curve.Bands[i]) + curve.LevelsDb[i];

        var peak = levels.Max();
        for (var i = 4; i < points.Length - 4; i += 2)
        {
            if (levels[i] < levels[i - 2] || levels[i] < levels[i + 2]) continue;
            if (!Flat(i - 2)) peak = Math.Max(peak, Climb(At, points[i - 2], points[i]));
            if (!Flat(i)) peak = Math.Max(peak, Climb(At, points[i], points[i + 2]));
        }
        return peak;

        // Where the curve is flat every point is as high as the next, and there's nothing to climb.
        bool Flat(int i) => Math.Abs(levels[i + 1] - levels[i]) < 1e-6 && Math.Abs(levels[i + 1] - levels[i + 2]) < 1e-6;
    }

    /// <summary>Highest value between two points with at most one peak in between (golden-section search).</summary>
    private static double Climb(Func<double, double> at, double low, double high)
    {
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
        var filters = _loudnessCurve.Value;
        double before = 0, after = 0;
        for (var i = 0; i < filters.Length; i++)
        {
            var energy = share[i / BandPoints] * Math.Pow(10, BandsDb(preset, LoudnessPlaces[i]) / 10);
            before += energy;
            after += energy * filters[i];
        }
        return 10 * Math.Log10(after / before);
    }

    /// <summary>
    /// How many dB a preset and the filters add to the loudness of music, given how much of its loudness is at each of
    /// <see cref="LoudnessHz"/>, on any scale.
    /// </summary>
    internal static double LoudnessDb(EqPreset preset, ParametricEq? filters, double[] energy)
    {
        var curve = filters?._loudnessCurve.Value;
        double before = 0, after = 0;
        for (var i = 0; i < energy.Length; i++)
        {
            before += energy[i];
            after += energy[i] * Math.Pow(10, BandsDb(preset, LoudnessPlaces[i]) / 10) * (curve?[i] ?? 1);
        }
        return 10 * Math.Log10(after / before);
    }

    /// <summary>The frequencies for the loudness: <see cref="BandPoints"/> across each octave.</summary>
    internal static double LoudnessHz(int point) =>
        EqBands.Frequencies[point / BandPoints] * Math.Pow(2, (point % BandPoints + 0.5) / BandPoints - 0.5);

    private static readonly (int Band, double Part)[] LoudnessPlaces =
        [.. Enumerable.Range(0, EqBands.Count * BandPoints).Select(i => Place(LoudnessHz(i)))];

    /// <summary>How many times the filters multiply the energy at each of those frequencies.</summary>
    private double[] LoudnessCurve()
    {
        const int rate = 48000;
        var filters = Active.Select(f => f.Coefficients(rate)).ToArray();
        return [.. Enumerable.Range(0, LoudnessPlaces.Length).Select(i =>
        {
            var phi = Math.Pow(Math.Sin(Math.PI * LoudnessHz(i) / rate), 2);
            return Math.Pow(10, filters.Sum(f => PeqFilter.ResponseDb(f, phi)) / 10);
        })];
    }

    /// <summary>
    /// The ten bands at any frequency, as Equalizer APO draws them: straight between bands on a logarithmic
    /// frequency scale, and level beyond the first and the last.
    /// </summary>
    internal static double BandsDb(EqPreset preset, double hz) => BandsDb(preset, Place(hz));

    private static double BandsDb(EqPreset preset, (int Band, double Part) place) => place.Part == 0
        ? preset.Gains[place.Band]
        : preset.Gains[place.Band] + place.Part * (preset.Gains[place.Band + 1] - preset.Gains[place.Band]);

    /// <summary>The band at or below a frequency, and how much of the way to the next one it is.</summary>
    private static (int Band, double Part) Place(double hz)
    {
        var bands = EqBands.Frequencies;
        if (hz <= bands[0]) return (0, 0);
        for (var i = 1; i < bands.Count; i++)
            if (hz <= bands[i]) return (i - 1, Math.Log(hz / bands[i - 1]) / Math.Log((double)bands[i] / bands[i - 1]));
        return (bands.Count - 1, 0);
    }
}

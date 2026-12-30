using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core;

/// <summary>A 10-band graphic EQ setting. Gains are in dB, one per <see cref="EqBands.Frequencies"/>.</summary>
public sealed record EqPreset(Genre Genre, IReadOnlyList<double> Gains)
{
    public const double MaxGain = 12;
    public const double MinGain = -12;

    public static EqPreset Create(Genre genre, params double[] gains)
    {
        if (gains.Length != EqBands.Count)
            throw new ArgumentException($"Expected {EqBands.Count} gains, got {gains.Length}.", nameof(gains));
        return new EqPreset(genre, gains.Select(g => Math.Clamp(g, MinGain, MaxGain)).ToArray());
    }

    /// <summary>Largest positive gain: the pre-amp must cut at least this much so boosted bands don't clip.</summary>
    public double Headroom => Math.Max(0, Gains.Max());

    /// <summary>How loud every preset aims to be, in dB relative to no EQ. Low enough to leave room for normal boosts.</summary>
    public const double TargetLoudness = -5;

    /// <summary>Extra room in dB above the biggest boost: filters can push a very loud song's peaks a little past it.</summary>
    public const double SafetyMargin = 1;

    /// <summary>
    /// Share of a song's perceived loudness in each band. Average of 28 songs across the app's genres,
    /// weighted the way loudness meters do (ITU-R BS.1770). Adds up to 1.
    /// </summary>
    private static readonly double[] LoudnessShare =
        [0.012, 0.085, 0.158, 0.154, 0.150, 0.153, 0.145, 0.089, 0.037, 0.017];

    /// <summary>Estimated loudness change, in dB, that the bands alone cause on typical music.</summary>
    public double LoudnessChange =>
        10 * Math.Log10(Gains.Select((gain, i) => LoudnessShare[i] * Math.Pow(10, gain / 10)).Sum());

    /// <summary>The other side of a comparison. This one never plays louder than it, whatever filters play on top of both.</summary>
    private EqPreset? Rival { get; init; }
    internal EqPreset MatchTo(EqPreset other) => this with { Rival = other };
    private double CutWith(ParametricEq? filters) => Rival is null ? 0 : (this with { Rival = null }).MatchCut(Rival, filters);

    /// <summary>
    /// Pre-amp in dB. Brings every preset to the same loudness so the volume doesn't jump between them,
    /// but always leaves room for the biggest boost plus <see cref="SafetyMargin"/>. Only a preset with a boost far
    /// above the rest of its bands needs that, and then it plays quieter.
    /// </summary>
    public double Preamp => Math.Min(Headroom > 0 ? -Headroom - SafetyMargin : 0, TargetLoudness - LoudnessChange) - CutWith(null);

    /// <summary>
    /// The pre-amp when parametric filters play on top of the bands. Same rules as <see cref="Preamp"/>, with the peak
    /// and the loudness of both together.
    /// </summary>
    public double PreampWith(ParametricEq? filters)
    {
        if (filters is null || filters.Filters.Count == 0) return Preamp;
        var peak = filters.PeakDb(this);
        return Math.Min(peak > 0 ? -peak - SafetyMargin : 0, TargetLoudness - LoudnessWith(filters)) - CutWith(filters);
    }

    /// <summary><see cref="LoudnessChange"/> with parametric filters on top of the bands.</summary>
    public double LoudnessWith(ParametricEq? filters) =>
        LoudnessChange + (filters is null || filters.Filters.Count == 0 ? 0 : filters.LoudnessEffect(this, LoudnessShare));

    /// <summary>
    /// The same for one song, given how its bands differ from typical music, in dB. Null means that it isn't known.
    /// </summary>
    public double LoudnessWith(ParametricEq? filters, IReadOnlyList<double>? song)
    {
        if (song is null) return LoudnessWith(filters);
        var share = LoudnessShare.Select((part, i) => part * Math.Pow(10, song[i] / 10)).ToArray();
        var all = share.Sum();
        for (var i = 0; i < share.Length; i++) share[i] /= all;
        return 10 * Math.Log10(Gains.Select((gain, i) => share[i] * Math.Pow(10, gain / 10)).Sum())
            + (filters is null || filters.Filters.Count == 0 ? 0 : filters.LoudnessEffect(this, share));
    }

    /// <summary>Additional attenuation for fair comparisons. Only the louder side changes.</summary>
    /// <param name="filters">Filters that play on top of both.</param>
    public double MatchCut(EqPreset other, ParametricEq? filters = null) =>
        Math.Max(0, LoudnessWith(filters) + PreampWith(filters) - (other.LoudnessWith(filters) + other.PreampWith(filters)));

    /// <summary>
    /// The same when the bands play somewhere else, with their own pre-amp, before the filters: the calibration's sample.
    /// </summary>
    internal double MatchCutBefore(EqPreset other, ParametricEq? filters) =>
        Math.Max(0, LoudnessWith(filters) + Preamp - (other.LoudnessWith(filters) + other.Preamp));

    /// <summary>What to add to <see cref="Preamp"/>'s own comparison cut, in dB either way, when the filters come after.</summary>
    internal double ComparisonChangeBefore(ParametricEq? filters) =>
        Rival is null ? 0 : (this with { Rival = null }).MatchCutBefore(Rival, filters) - CutWith(null);
}

public static class EqBands
{
    public static IReadOnlyList<int> Frequencies { get; } = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    public static int Count => Frequencies.Count;

    public static string Label(int hz) => hz >= 1000 ? $"{hz / 1000}k" : hz.ToString();
}

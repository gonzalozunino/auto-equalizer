using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core.Listening;

/// <summary>
/// How loud an equalizer makes music whose bands were measured by <see cref="SongListener"/>. Between two bands the spectrum
/// is taken to fall as typical music does. docs/loudness-matching.md compares it with the loudness of real songs.
/// </summary>
public static class MeasuredMusic
{
    private const double TopHz = 20000; // The listener measures up to here.

    /// <summary>The perceived loudness of typical music at each point of <see cref="ParametricEq.LoudnessHz"/>. The points are evenly spread in pitch.</summary>
    private static readonly double[] Typical = [.. Enumerable.Range(0, EqBands.Count * ParametricEq.BandPoints).Select(i =>
    {
        var hz = ParametricEq.LoudnessHz(i);
        return hz > TopHz ? 0 : hz * Math.Pow(10, (SongListener.TypicalDb(hz) + SongListener.KWeightDb(hz)) / 10);
    })];

    /// <param name="bands">Difference from typical music in each band, in dB. Only the balance between them counts.</param>
    internal static double LoudnessDb(EqPreset preset, ParametricEq? filters, IReadOnlyList<double> bands) =>
        ParametricEq.LoudnessDb(preset, filters, Energy(bands));

    /// <summary>Halfway between two measurements, each counting the same however loud it was.</summary>
    public static double[] Between(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        double all = Energy(a).Sum(), other = Energy(b).Sum();
        return [.. a.Zip(b, (x, y) => 10 * Math.Log10((Math.Pow(10, x / 10) / all + Math.Pow(10, y / 10) / other) / 2))];
    }

    private static double[] Energy(IReadOnlyList<double> bands) =>
        [.. Typical.Select((energy, i) => energy * Math.Pow(10, bands[i / ParametricEq.BandPoints] / 10))];
}

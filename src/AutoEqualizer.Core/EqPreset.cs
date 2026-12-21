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

    /// <summary>Largest positive gain; used as pre-amp reduction so boosted bands don't clip.</summary>
    public double Headroom => Math.Max(0, Gains.Max());
}

public static class EqBands
{
    public static IReadOnlyList<int> Frequencies { get; } = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    public static int Count => Frequencies.Count;

    public static string Label(int hz) => hz >= 1000 ? $"{hz / 1000}k" : hz.ToString();
}

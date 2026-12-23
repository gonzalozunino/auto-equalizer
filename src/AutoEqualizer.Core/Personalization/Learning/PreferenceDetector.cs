namespace AutoEqualizer.Core.Personalization.Learning;

/// <summary>A part of the EQ that people have a name for.</summary>
public enum ToneRegion
{
    /// <summary>31 to 125 Hz.</summary>
    Bass,

    /// <summary>250 Hz to 2 kHz.</summary>
    Mids,

    /// <summary>4 to 16 kHz.</summary>
    Treble,
}

/// <summary>A part of the EQ and which way it goes: 1 for more of it, -1 for less.</summary>
public readonly record struct Tone(ToneRegion Region, int Direction);

/// <summary>Finds what a genre's saved edits have in common. It looks at one genre at a time and never guesses about others.</summary>
internal static class PreferenceDetector
{
    /// <summary>Edits that must agree, after taking away the ones that disagree.</summary>
    public const int MinVotes = 3;

    /// <summary>The most a band may move, in dB.</summary>
    public const double MaxShift = 1;

    /// <summary>The most one edit may count for on a band, in dB.</summary>
    public const double MaxDelta = 2;

    private const double MinDelta = 0.5;

    public static IReadOnlyList<ToneRegion> Regions { get; } = [ToneRegion.Bass, ToneRegion.Mids, ToneRegion.Treble];

    public static Range Bands(ToneRegion region) => region switch
    {
        ToneRegion.Bass => 0..3,
        ToneRegion.Mids => 3..7,
        _ => 7..10,
    };

    /// <summary>
    /// How far each band moved in one save, or null if the save says nothing about tone: the same amount on every band is
    /// a volume change, and less than 0.5 dB is too little. No single save counts for more than 2 dB.
    /// </summary>
    public static double[]? Measure(IReadOnlyList<double> before, IReadOnlyList<double> after)
    {
        if (!AreGains(before) || !AreGains(after)) return null;
        var delta = after.Zip(before, (to, from) => to - from).ToArray();
        if (delta.Max() - delta.Min() < MinDelta) return null;
        for (var i = 0; i < delta.Length; i++)
            delta[i] = Math.Abs(delta[i]) < MinDelta ? 0 : Math.Clamp(delta[i], -MaxDelta, MaxDelta);
        return delta.All(x => x == 0) ? null : delta;
    }

    /// <summary>
    /// The lasting change per band, in dB. Opposite edits cancel out, and the more edits agree, the closer it gets to half of
    /// their average.
    /// </summary>
    public static double[] Shift(IReadOnlyList<double[]> deltas)
    {
        var shift = new double[EqBands.Count];
        for (var band = 0; band < shift.Length; band++)
        {
            var votes = deltas.Select(delta => delta[band]).Where(x => x != 0).ToArray();
            var balance = votes.Sum(Math.Sign);
            if (Math.Abs(balance) < MinVotes) continue;
            var mean = votes.Average();
            if (Math.Sign(mean) != Math.Sign(balance)) continue;
            shift[band] = Math.Clamp(mean * Math.Min(6, Math.Abs(balance)) / 12, -MaxShift, MaxShift);
        }
        return shift;
    }

    /// <summary>Which way a region goes overall, or 0 if it doesn't move.</summary>
    public static int Direction(IReadOnlyList<double> shift, ToneRegion region)
    {
        var bands = shift.ToArray()[Bands(region)];
        var sum = Math.Sign(bands.Sum());
        return sum != 0 ? sum : Math.Sign(bands.MaxBy(Math.Abs));
    }

    /// <summary>The same shift with every other region left at zero.</summary>
    public static double[] Only(IReadOnlyList<double> shift, ToneRegion region)
    {
        var (start, length) = Bands(region).GetOffsetAndLength(EqBands.Count);
        return shift.Select((x, i) => i >= start && i < start + length ? x : 0).ToArray();
    }

    private static bool AreGains(IReadOnlyList<double> gains) =>
        gains.Count == EqBands.Count && gains.All(x => x >= EqPreset.MinGain && x <= EqPreset.MaxGain); // False for NaN.
}

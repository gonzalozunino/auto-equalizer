namespace AutoEqualizer.Core.AdaptiveModel;

/// <summary>
/// What the model looks at: the newest unbroken run of sound, summed up in a few numbers. Training and prediction both
/// use this code. Loudness and peaks only decide whether a window is usable and never reach the model, so turning the
/// volume up or down can't change a score. Bass and highs are each compared with the mids, as the natural logarithm of
/// the ratio, so an excess in one doesn't hide or fake an excess in the other.
/// </summary>
/// <param name="Seconds">Length of the run, from 3 to 8.</param>
/// <param name="Bass">Median bass to mid ratio.</param>
/// <param name="High">Median high to mid ratio.</param>
/// <param name="LastingBass">
/// The median or the lowest of the newest 3 seconds, whichever is lower. A peak shorter than 3 seconds can't raise it.
/// </param>
/// <param name="LastingHigh">The same for the highs.</param>
internal readonly record struct ToneWindow(int Seconds, double Bass, double High, double LastingBass, double LastingHigh)
{
    public const int MaxFrames = 8;
    public const int MinFrames = 3;
    public const double SilenceDb = -55;

    /// <summary>Valid levels. Float PCM may go over full scale, so a little headroom above 0 dB is accepted.</summary>
    public const double MinDb = -200, MaxDb = 12;

    /// <summary>Peak minus RMS. A sine or a square wave stays below this; music doesn't, unless crushed by clipping.</summary>
    public const double MinCrestDb = 3.5;

    /// <summary>No steady sound puts more than all of its energy in the two bands together.</summary>
    public const double MaxShareSum = 1.05;

    /// <summary>Most a ratio may vary: within the newest 3 seconds, and on average per second.</summary>
    public const double MaxRecentSpread = 2.5, MaxMeanStep = 1.5;

    /// <summary>False if the window is empty, too short, silent, malformed or too erratic to judge.</summary>
    public static bool TryCreate(ReadOnlySpan<SpectrumFrame> history, out ToneWindow window)
    {
        window = default;
        if (history.Length > MaxFrames)
            history = history[^MaxFrames..];

        // One malformed frame means the measurements can't be trusted. A silent one only starts the run again.
        var start = 0;
        for (var i = 0; i < history.Length; i++)
        {
            if (!IsWellFormed(history[i]))
                return false;
            if (history[i].RmsDb <= SilenceDb)
                start = i + 1;
        }
        var run = history[start..];
        if (run.Length < MinFrames)
            return false;

        Span<double> bass = stackalloc double[run.Length];
        Span<double> high = stackalloc double[run.Length];
        for (var i = 0; i < run.Length; i++)
        {
            if (run[i].PeakDb - run[i].RmsDb < MinCrestDb || run[i].BassShare + run[i].HighShare > MaxShareSum)
                return false;
            var mid = 1 - run[i].BassShare - run[i].HighShare;
            bass[i] = LogRatio(run[i].BassShare, mid);
            high[i] = LogRatio(run[i].HighShare, mid);
        }
        if (IsErratic(bass) || IsErratic(high))
            return false;

        var bassRecent = Min(bass[^MinFrames..]);
        var highRecent = Min(high[^MinFrames..]);
        double bassMedian = Median(bass), highMedian = Median(high);
        window = new ToneWindow(run.Length, bassMedian, highMedian, Math.Min(bassMedian, bassRecent), Math.Min(highMedian, highRecent));
        return true;
    }

    // The comparisons are written so that NaN fails them.
    private static bool IsWellFormed(in SpectrumFrame frame) =>
        frame.RmsDb is >= MinDb and <= MaxDb &&
        frame.PeakDb is >= MinDb and <= MaxDb &&
        frame.PeakDb >= frame.RmsDb - 1e-6 && // A peak can't be below the mean; the slack is for rounding.
        frame.BassShare is >= 0 and <= 1 &&
        frame.HighShare is >= 0 and <= 1;

    private static double LogRatio(double share, double mid) => Math.Log(Math.Max(share, 1e-6) / Math.Max(mid, 1e-3));

    private static bool IsErratic(ReadOnlySpan<double> values)
    {
        double steps = 0;
        for (var i = 1; i < values.Length; i++)
            steps += Math.Abs(values[i] - values[i - 1]);
        var recent = values[^MinFrames..];
        return steps / (values.Length - 1) > MaxMeanStep || Max(recent) - Min(recent) > MaxRecentSpread;
    }

    private static double Min(ReadOnlySpan<double> values)
    {
        var min = values[0];
        foreach (var value in values)
            min = Math.Min(min, value);
        return min;
    }

    private static double Max(ReadOnlySpan<double> values)
    {
        var max = values[0];
        foreach (var value in values)
            max = Math.Max(max, value);
        return max;
    }

    /// <summary>Sorts the values in place.</summary>
    private static double Median(Span<double> values)
    {
        values.Sort();
        var middle = values.Length / 2;
        return values.Length % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }
}

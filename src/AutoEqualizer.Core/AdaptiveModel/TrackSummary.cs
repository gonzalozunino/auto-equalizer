namespace AutoEqualizer.Core.AdaptiveModel;

/// <summary>
/// Experimental, not used by the app. The median of one number over a track, in fixed memory however long the track is.
/// Values are counted in 1,000 equal steps from <paramref name="min"/> to <paramref name="max"/>, so the result is off
/// by half a step at most. Values outside the range count at its ends.
/// </summary>
internal sealed class TrackSummary(double min, double max)
{
    /// <summary>A track heard for less than this says too little.</summary>
    public const int MinSeconds = 10;

    private readonly int[] _steps = new int[1000];
    private int _count;

    public void Add(double value)
    {
        if (!double.IsFinite(value))
            return;
        _steps[(int)Math.Clamp((value - min) / (max - min) * _steps.Length, 0, _steps.Length - 1)]++;
        _count++;
    }

    /// <summary>Null if there were too few seconds. Starts again for the next track either way.</summary>
    public double? Take()
    {
        double? median = null;
        if (_count >= MinSeconds)
        {
            var step = 0;
            for (var seen = _steps[0]; seen * 2 < _count; seen += _steps[step])
                step++;
            median = min + (step + 0.5) * (max - min) / _steps.Length;
        }
        Array.Clear(_steps);
        _count = 0;
        return median;
    }
}

namespace AutoEqualizer.Core.AdaptiveModel;

/// <summary>One track's estimate for each band. The unit is up to the caller.</summary>
internal readonly record struct ToneEstimate(double Bass, double High);

/// <summary>
/// Experimental, not used by the app. Combines the estimates of the last few different tracks on one output device,
/// each with the same weight, so that a single unusual song can't decide. A song played again replaces its earlier
/// estimate instead of counting twice. Changing the device starts over.
/// </summary>
/// <param name="size">How many different tracks it takes. There is no answer before that.</param>
/// <param name="trimmed">
/// False for the median. True for the mean without the highest and lowest fifth, and at least one on each side.
/// </param>
internal sealed class TrackWindow(int size, bool trimmed)
{
    private readonly List<(long Track, ToneEstimate Estimate)> _tracks = new(size + 1);
    private readonly double[] _sorted = new double[size];
    private string? _device;

    /// <summary>Call it when the output device may have changed. True if it did and everything was forgotten.</summary>
    public bool UseDevice(string device)
    {
        if (device == _device)
            return false;
        _device = device;
        _tracks.Clear();
        return true;
    }

    public void Add(long track, ToneEstimate estimate)
    {
        if (!double.IsFinite(estimate.Bass) || !double.IsFinite(estimate.High))
            return;
        for (var i = _tracks.Count - 1; i >= 0; i--)
            if (_tracks[i].Track == track)
                _tracks.RemoveAt(i);
        _tracks.Add((track, estimate));
        if (_tracks.Count > size)
            _tracks.RemoveAt(0);
    }

    /// <summary>Null until there are enough different tracks.</summary>
    public ToneEstimate? Combined
    {
        get
        {
            if (_tracks.Count < size)
                return null;
            for (var i = 0; i < size; i++)
                _sorted[i] = _tracks[i].Estimate.Bass;
            var bass = Middle();
            for (var i = 0; i < size; i++)
                _sorted[i] = _tracks[i].Estimate.High;
            return new ToneEstimate(bass, Middle());
        }
    }

    private double Middle()
    {
        Array.Sort(_sorted);
        var cut = trimmed ? Math.Max(1, size / 5) : (size - 1) / 2;
        double sum = 0;
        for (var i = cut; i < size - cut; i++)
            sum += _sorted[i];
        return sum / (size - 2 * cut);
    }
}

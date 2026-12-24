namespace AutoEqualizer.Core.Adaptive;

/// <summary>Temporary, broad cuts. Values are absolute dB relative to the current preset, never accumulated.</summary>
public readonly record struct AdaptiveCorrection(double BassDb, double HighDb)
{
    public EqPreset Apply(EqPreset basis)
    {
        if (this == default) return basis;
        if (!(BassDb is >= -2 and <= 0 && HighDb is >= -2 and <= 0))
            throw new ArgumentOutOfRangeException(nameof(AdaptiveCorrection));
        var gains = basis.Gains.ToArray();
        gains[0] += BassDb;
        gains[1] += BassDb;
        gains[2] += 0.7 * BassDb;
        gains[3] += 0.3 * BassDb;
        gains[7] += 0.35 * HighDb;
        gains[8] += HighDb;
        gains[9] += HighDb;
        return EqPreset.Create(basis.Genre, gains);
    }
}

/// <summary>
/// DSP controller for the default output mix. Require persistent excess energy before cutting.
/// A wider release threshold avoids chasing the effect of our own EQ on the next observation.
/// </summary>
public sealed class AdaptiveEq
{
    private int _quiet;
    private readonly Band _bass = new(0.62, 0.43);
    private readonly Band _high = new(0.22, 0.12);

    public AdaptiveCorrection Observe(PlaybackAnalysis frame)
    {
        if (frame.RmsDb < -55 || !double.IsFinite(frame.RmsDb) ||
            !double.IsFinite(frame.BassShare) || !double.IsFinite(frame.HighShare))
        {
            _bass.BreakStreak();
            _high.BreakStreak();
            if (++_quiet >= 3) Reset();
        }
        else
        {
            _quiet = 0;
            _bass.Observe(frame.BassShare);
            _high.Observe(frame.HighShare);
        }
        return new(_bass.Cut, _high.Cut);
    }

    public void Reset()
    {
        _quiet = 0;
        _bass.Reset();
        _high.Reset();
    }

    private sealed class Band(double enter, double release)
    {
        private int _strong, _weak;
        private bool _active;
        public double Cut { get; private set; }

        public void Observe(double share)
        {
            _strong = share >= enter ? Math.Min(3, _strong + 1) : 0;
            _weak = share < release ? Math.Min(3, _weak + 1) : 0;
            if (_strong == 3) _active = true;
            if (_weak == 3) _active = false;
            Cut = Math.Clamp(Cut + (_active ? -0.5 : 0.5), -2, 0);
        }

        public void BreakStreak() => _strong = _weak = 0;

        public void Reset()
        {
            BreakStreak();
            _active = false;
            Cut = 0;
        }
    }
}

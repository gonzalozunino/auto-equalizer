namespace AutoEqualizer.Core;

/// <summary>
/// Smoothly glides 10-band EQ gains from the current curve to a target curve using cubic ease-out,
/// quantizing to 0.1 dB so callers only write to Equalizer APO when a band actually changes.
/// </summary>
public sealed class EqGlide
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMilliseconds(420);
    private const double ToleranceDb = 0.05;

    private readonly TimeSpan _duration;
    private double[] _start = new double[EqBands.Count];
    private double[] _current = new double[EqBands.Count];
    private double[] _target = new double[EqBands.Count];
    private double[] _lastEmitted = new double[EqBands.Count];
    private TimeSpan _startedAt;

    public EqGlide() : this(DefaultDuration) { }

    public EqGlide(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration), "Duration must be positive.");
        _duration = duration;
    }

    public bool IsActive { get; private set; }

    /// <summary>Current 10-band gains, quantized to 0.1 dB.</summary>
    public IReadOnlyList<double> Current => _current;

    /// <summary>Target 10-band gains, quantized to 0.1 dB.</summary>
    public IReadOnlyList<double> Target => _target;

    /// <summary>Immediately sets current and target gains and stops any active glide.</summary>
    public void Snap(IReadOnlyList<double> gains)
    {
        var q = Quantize(gains);
        _start = [.. q];
        _current = [.. q];
        _target = [.. q];
        _lastEmitted = [.. q];
        IsActive = false;
    }

    /// <summary>
    /// Starts gliding from the current interpolated position toward <paramref name="target"/>.
    /// Returns false when already at <paramref name="target"/> (within 0.05 dB on every band).
    /// </summary>
    public bool Start(IReadOnlyList<double> target, TimeSpan now)
    {
        var nextTarget = Quantize(target);
        var from = IsActive ? EvaluateExact(now) : [.. _current];

        var atTarget = SameQuantized(_lastEmitted, nextTarget);
        if (atTarget)
        {
            for (var i = 0; i < EqBands.Count; i++)
            {
                if (Math.Abs(from[i] - nextTarget[i]) > ToleranceDb)
                {
                    atTarget = false;
                    break;
                }
            }
        }

        if (atTarget)
        {
            _start = [.. nextTarget];
            _current = [.. nextTarget];
            _target = [.. nextTarget];
            IsActive = false;
            return false;
        }

        _start = from;
        _current = Quantize(from);
        _target = nextTarget;
        _startedAt = now;
        IsActive = true;
        return true;
    }

    /// <summary>
    /// Advances interpolation to <paramref name="now"/>. Returns true only when the quantized 0.1 dB gains
    /// differ from the last emitted frame. Completes cleanly at t &gt;= 1 with exact target values.
    /// </summary>
    public bool Step(TimeSpan now, out double[] gains)
    {
        if (!IsActive)
        {
            gains = [.. _current];
            return false;
        }

        var t = (now - _startedAt).TotalMilliseconds / _duration.TotalMilliseconds;
        if (t >= 1)
        {
            IsActive = false;
            _start = [.. _target];
            _current = [.. _target];
            gains = [.. _target];
            if (SameQuantized(_lastEmitted, _target)) return false;
            _lastEmitted = [.. _target];
            return true;
        }

        var exact = EvaluateExact(now);
        var next = Quantize(exact);
        _current = next;
        gains = [.. next];
        if (SameQuantized(_lastEmitted, next)) return false;
        _lastEmitted = [.. next];
        return true;
    }

    /// <summary>Clamps every band to [MinGain, MaxGain] and rounds to 0.1 dB.</summary>
    public static double[] Quantize(IReadOnlyList<double> gains)
    {
        ArgumentNullException.ThrowIfNull(gains);
        if (gains.Count != EqBands.Count)
            throw new ArgumentException($"Expected {EqBands.Count} gains, got {gains.Count}.", nameof(gains));
        var result = new double[EqBands.Count];
        for (var i = 0; i < EqBands.Count; i++) result[i] = QuantizeBand(gains[i]);
        return result;
    }

    /// <summary>True when both curves quantize to identical 0.1 dB values on every band.</summary>
    public static bool SameQuantized(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (Math.Abs(QuantizeBand(a[i]) - QuantizeBand(b[i])) >= 0.001) return false;
        }
        return true;
    }

    private double[] EvaluateExact(TimeSpan now)
    {
        var t = Math.Clamp((now - _startedAt).TotalMilliseconds / _duration.TotalMilliseconds, 0, 1);
        var u = 1.0 - t;
        var ease = 1.0 - u * u * u;
        var result = new double[EqBands.Count];
        for (var i = 0; i < EqBands.Count; i++)
            result[i] = _start[i] + (_target[i] - _start[i]) * ease;
        return result;
    }

    private static double QuantizeBand(double gain)
    {
        var clamped = Math.Clamp(gain, EqPreset.MinGain, EqPreset.MaxGain);
        var rounded = Math.Round(clamped, 1, MidpointRounding.AwayFromZero);
        return rounded == 0 ? 0 : rounded;
    }
}

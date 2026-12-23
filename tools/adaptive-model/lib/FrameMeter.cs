using AutoEqualizer.Core.AdaptiveModel;

/// <summary>Measurements the app doesn't have. Only used to see whether one more would help.</summary>
/// <param name="SubShare">Energy share below a one-pole low-pass at 60 Hz.</param>
/// <param name="LowMidShare">Energy share between one-pole splits at 160 and 500 Hz.</param>
/// <param name="BassCrestDb">Loudest 50 ms of the bass band next to its mean over the second.</param>
internal readonly record struct ExtraMeasures(double SubShare, double LowMidShare, double BassCrestDb);

/// <summary>
/// Turns interleaved PCM into one <see cref="SpectrumFrame"/> per second, as docs/adaptive-model.md specifies. Each
/// channel has filters of its own, which keep their state from one second to the next.
/// </summary>
internal sealed class FrameMeter
{
    private readonly double _lowStep, _midStep, _subStep, _lowMidStep;
    private readonly double[] _low, _mid, _sub, _lowMid;
    private readonly int _slot;
    private double _total, _sumLow, _sumHigh, _sumSub, _sumLowMid, _peak, _slotSum, _slotMax;
    private int _count;

    public FrameMeter(int rate, int channels)
    {
        (_lowStep, _midStep, _subStep, _lowMidStep) = (Step(160), Step(3500), Step(60), Step(500));
        (_low, _mid, _sub, _lowMid) = (new double[channels], new double[channels], new double[channels], new double[channels]);
        _slot = rate / 20 * channels;
        double Step(double hz) => 1 - Math.Exp(-2 * Math.PI * hz / rate);
    }

    public void Add(int channel, double x)
    {
        var low = _low[channel] += _lowStep * (x - _low[channel]);
        var mid = _mid[channel] += _midStep * (x - _mid[channel]);
        var sub = _sub[channel] += _subStep * (x - _sub[channel]);
        var lowMid = _lowMid[channel] += _lowMidStep * (x - _lowMid[channel]);
        _total += x * x;
        _sumLow += low * low;
        _sumHigh += (x - mid) * (x - mid);
        _sumSub += sub * sub;
        _sumLowMid += (lowMid - low) * (lowMid - low);
        _peak = Math.Max(_peak, Math.Abs(x));
        _slotSum += low * low;
        if (++_count % _slot == 0)
        {
            _slotMax = Math.Max(_slotMax, _slotSum);
            _slotSum = 0;
        }
    }

    /// <summary>Closes the second. Digital silence is reported at the -200 dB floor with no shares.</summary>
    public (SpectrumFrame Frame, ExtraMeasures Extra) Take()
    {
        var frame = new SpectrumFrame(-200, -200, 0, 0);
        var extra = default(ExtraMeasures);
        if (_total / _count > 1e-20)
        {
            frame = new SpectrumFrame(10 * Math.Log10(_total / _count), 20 * Math.Log10(_peak), _sumLow / _total, _sumHigh / _total);
            var crest = 10 * Math.Log10(Math.Max(1e-20, _slotMax / _slot) / Math.Max(1e-20, _sumLow / _count));
            extra = new ExtraMeasures(_sumSub / _total, _sumLowMid / _total, crest);
        }
        _total = _sumLow = _sumHigh = _sumSub = _sumLowMid = _peak = _slotSum = _slotMax = 0;
        _count = 0;
        return (frame, extra);
    }
}

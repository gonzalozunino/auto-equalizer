namespace AutoEqualizer.Core.Adaptive;

/// <summary>One second of aggregate power measurements. No audio samples leave the analyzer.</summary>
public readonly record struct PlaybackAnalysis(double RmsDb, double PeakDb, double BassShare, double HighShare);

/// <summary>Streaming band energy estimates. Independent filter state avoids phase cancellation across channels.</summary>
public sealed class PlaybackAnalyzer
{
    private readonly int _rate;
    private readonly double[] _low, _mid;
    private readonly double _lowStep, _midStep;
    private double _energy, _bass, _high, _peak;
    private int _frames;

    public PlaybackAnalyzer(int rate, int channels)
    {
        if (rate is < 22050 or > 384000) throw new ArgumentOutOfRangeException(nameof(rate));
        if (channels is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(channels));
        _rate = rate;
        _low = new double[channels];
        _mid = new double[channels];
        _lowStep = 1 - Math.Exp(-2 * Math.PI * 160 / rate);
        _midStep = 1 - Math.Exp(-2 * Math.PI * 3500 / rate);
    }

    public void Push(ReadOnlySpan<float> interleaved, Action<PlaybackAnalysis> report)
    {
        if (interleaved.Length % _low.Length != 0) throw new ArgumentException("Expected complete frames.");
        for (var offset = 0; offset < interleaved.Length; offset += _low.Length)
        {
            for (int ch = 0; ch < _low.Length; ch++)
            {
                double x = interleaved[offset + ch];
                if (!double.IsFinite(x)) x = 0;
                _low[ch] += _lowStep * (x - _low[ch]);
                _mid[ch] += _midStep * (x - _mid[ch]);
                var high = x - _mid[ch];
                _peak = Math.Max(_peak, Math.Abs(x));
                _energy += x * x;
                _bass += _low[ch] * _low[ch];
                _high += high * high;
            }
            if (++_frames < _rate) continue;
            var total = Math.Max(1e-20, _energy);
            var frame = new PlaybackAnalysis(10 * Math.Log10(total / (_frames * _low.Length)),
                20 * Math.Log10(Math.Max(1e-12, _peak)), _bass / total, _high / total);
            _frames = 0;
            _bass = _high = _peak = _energy = 0;
            report(frame);
        }
    }
}

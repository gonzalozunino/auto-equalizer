using AutoEqualizer.Core.AdaptiveModel;

/// <summary>How the evidence of several tracks overrules the fixed rule for one band.</summary>
/// <param name="Quantile">Which track of the window counts: 0.2 is a low one, 0.5 the median.</param>
/// <param name="On">From this ratio to the mids up (natural logarithm), the cut stays on whatever the fixed rule says.</param>
/// <param name="Spread">
/// How far apart the low and the high tracks must be for a fault. A fault moves all tracks alike and leaves this as it
/// was, so it only says whether the songs differ enough for "all of them have too much" to mean something.
/// </param>
/// <param name="Clear">Up to this one, the cut stays off whatever the fixed rule says.</param>
internal sealed record BandRule(double Quantile, double On, double Clear, double Spread = 0)
{
    public static readonly BandRule Unused = new(0.5, double.PositiveInfinity, double.NegativeInfinity);
}

/// <summary>
/// The fixed rule, second by second, overruled by the last few different tracks when those are clear. Until there are
/// enough tracks, and whenever they are undecided, it is exactly the fixed rule.
/// </summary>
internal sealed class HybridDetector(int size, BandRule bass, BandRule high) : ISessionDetector
{
    private enum Verdict { Unknown, Fault, Clear }

    private readonly TrackWindow _window = new(size, trimmed: false);
    private readonly EverySecond _fixed = new(ThresholdDetector.Fixed);
    private Verdict _bass, _high;

    public Decision Now => new(Decide(_bass, _fixed.Now.Bass), Decide(_high, _fixed.Now.High));

    public void UseDevice(string device)
    {
        _fixed.UseDevice(device);
        if (_window.UseDevice(device))
            (_bass, _high) = (default, default);
    }

    public void Hear(SpectrumFrame frame) => _fixed.Hear(frame);

    public void EndTrack(Track track, int cut)
    {
        if (track.Estimates[cut].Ratios is not { } ratios)
            return;
        _window.Add(track.Source.Seed, ratios);
        _bass = Judge(_bass, bass, _window.Quantile(bass.Quantile)?.Bass, _window.Quantile(1 - bass.Quantile)?.Bass);
        _high = Judge(_high, high, _window.Quantile(high.Quantile)?.High, _window.Quantile(1 - high.Quantile)?.High);
    }

    private static Verdict Judge(Verdict before, BandRule rule, double? low, double? top)
    {
        if (low is not { } v || top is not { } t)
            return Verdict.Unknown;
        // 2.5 dB of slack, more than the host's own 2 dB cut takes away.
        var on = before == Verdict.Fault ? rule.On - 0.25 * Math.Log(10) : rule.On;
        return v >= on && t - v >= rule.Spread ? Verdict.Fault : v <= rule.Clear ? Verdict.Clear : Verdict.Unknown;
    }

    private static bool Decide(Verdict verdict, bool fixedRule) => verdict switch { Verdict.Fault => true, Verdict.Clear => false, _ => fixedRule };
}

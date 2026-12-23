using AutoEqualizer.Core.AdaptiveModel;

internal readonly record struct Decision(bool Bass, bool High, bool Abstained = false, bool Undecided = false);

/// <summary>Turns frames into on/off decisions, one second at a time. One instance follows one stream.</summary>
internal interface IDetector
{
    Decision Next(ReadOnlySpan<SpectrumFrame> history);
}

/// <summary>On after 3 seconds in a row at or over a share, off after 3 below a lower one, reset by 3 silent ones.</summary>
internal sealed class ThresholdDetector(double bassOn, double bassOff, double highOn, double highOff) : IDetector
{
    public static ThresholdDetector Fixed() => new(0.62, 0.43, 0.22, 0.12);

    /// <summary>
    /// The same rule with the on levels that "train" prints, set on the same data and with the same limit on false
    /// activations as the model. The off levels keep their proportion to the on levels. This shows how much of a
    /// difference is the model and how much is only where the thresholds are.
    /// </summary>
    public static ThresholdDetector Retuned() => new(0.689, 0.689 * 0.43 / 0.62, 0.101, 0.101 * 0.12 / 0.22);

    private Latch _bass, _high;
    private int _silent;

    public Decision Next(ReadOnlySpan<SpectrumFrame> history)
    {
        var frame = history[^1];
        if (frame.RmsDb <= ToneWindow.SilenceDb || double.IsNaN(frame.RmsDb))
        {
            // A shorter silence keeps the state but breaks the count of seconds in a row.
            (_bass, _high) = ++_silent >= 3 ? default : (_bass with { Count = 0 }, _high with { Count = 0 });
        }
        else
        {
            _silent = 0;
            _bass.Step(frame.BassShare >= bassOn, frame.BassShare < bassOff);
            _high.Step(frame.HighShare >= highOn, frame.HighShare < highOff);
        }
        return new(_bass.On, _high.On);
    }
}

/// <summary>
/// The model behind the simplest host. A score from 0.5 turns it on at once, because the model already asks for 3
/// seconds. It turns off after 3 seconds in a row under a score that is 4 dB further down, so that the host's own 2 dB
/// cut doesn't turn it off. An abstention changes nothing, unless they fill a whole window of 8 seconds.
/// </summary>
internal sealed class ModelDetector : IDetector
{
    private const double ReleaseDb = 4;

    private static readonly TonePredictor Predictor = new();
    private Latch _bass, _high;
    private int _abstained;

    public static double Release(ToneHead head) => 1 / (1 + Math.Exp(head.Weight * ReleaseDb * Math.Log(10) / 10));

    public Decision Next(ReadOnlySpan<SpectrumFrame> history)
    {
        var prediction = Predictor.Predict(history);
        if (prediction == default)
        {
            if (++_abstained >= ToneWindow.MaxFrames)
                (_bass, _high) = (default, default);
            return new(_bass.On, _high.On, Abstained: true);
        }
        _abstained = 0;
        Follow(ref _bass, prediction.BassExcess, Release(ToneModel.Bass));
        Follow(ref _high, prediction.HighExcess, Release(ToneModel.High));
        return new(_bass.On, _high.On, Undecided: prediction.Confidence == 0);
    }

    private static void Follow(ref Latch latch, double score, double release)
    {
        if (score >= ToneModel.Yes)
            latch = new Latch { On = true };
        else
            latch.Step(false, score < release);
    }
}

internal struct Latch
{
    public bool On;
    public int Count;

    public void Step(bool wantsOn, bool wantsOff)
    {
        Count = (On ? wantsOff : wantsOn) ? Count + 1 : 0;
        if (Count >= 3)
            (On, Count) = (!On, 0);
    }
}

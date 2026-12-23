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
    /// activations as the model. This shows how much of a
    /// difference is the model and how much is only where the thresholds are.
    /// </summary>
    public static ThresholdDetector Retuned() => On(0.689, 0.101);

    /// <summary>The fixed rule with other on levels. The off levels keep their proportion to them.</summary>
    public static ThresholdDetector On(double bass, double high) => new(bass, bass * 0.43 / 0.62, high, high * 0.12 / 0.22);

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
/// <param name="bassYes">Log-odds of the bass score that turns it on. 0 is a score of 0.5.</param>
/// <param name="highYes">The same for the highs.</param>
internal sealed class ModelDetector(double bassYes = 0, double highYes = 0) : IDetector
{
    /// <summary>What 4 dB are on the log scale of the ratios.</summary>
    public static readonly double ReleaseStep = 4 * Math.Log(10) / 10;

    private static readonly TonePredictor Predictor = new();
    private Latch _bass, _high;
    private int _abstained;

    private readonly double _bassOn = Score(bassYes), _bassOff = Score(bassYes - ToneModel.Bass.Weight * ReleaseStep);
    private readonly double _highOn = Score(highYes), _highOff = Score(highYes - ToneModel.High.Weight * ReleaseStep);

    private static double Score(double logOdds) => 1 / (1 + Math.Exp(-logOdds));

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
        Follow(ref _bass, prediction.BassExcess, _bassOn, _bassOff);
        Follow(ref _high, prediction.HighExcess, _highOn, _highOff);
        return new(_bass.On, _high.On, Undecided: prediction.Confidence == 0);
    }

    private static void Follow(ref Latch latch, double score, double on, double off)
    {
        if (score >= on)
            latch = new Latch { On = true };
        else
            latch.Step(false, score < off);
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

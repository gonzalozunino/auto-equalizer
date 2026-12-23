namespace AutoEqualizer.Core.AdaptiveModel;

/// <summary>
/// Experimental. Guesses whether the last seconds of sound have a lasting excess of bass or highs, with a tiny
/// statistical model trained on synthetic sound only. It did not beat fixed thresholds on held-out sound, and it can't
/// tell a fault from a deliberately bass-heavy or bright mix: see docs/adaptive-model.md before using it. It keeps no
/// state, allocates nothing and can be shared between threads.
/// </summary>
public sealed class TonePredictor
{
    /// <summary>
    /// Scores the newest 8 frames, one per second, oldest first. Returns <c>(0, 0, 0)</c> when it can't judge: fewer
    /// than 3 seconds since the last silence, malformed or erratic frames, or sound unlike the training data. In the
    /// undecided zone it returns the scores with a confidence of 0, so a host can see evidence fade after a correction.
    /// </summary>
    public TonePrediction Predict(ReadOnlySpan<SpectrumFrame> history)
    {
        if (!ToneWindow.TryCreate(history, out var window) || !ToneModel.Covers(window))
            return default;

        var bass = ToneModel.Bass.Score(window.LastingBass);
        var high = ToneModel.High.Score(window.LastingHigh);
        var excess = Math.Max(bass, high);
        double margin = 0;
        if (excess >= ToneModel.Yes)
            margin = (excess - ToneModel.Yes) / (1 - ToneModel.Yes);
        else if (bass <= ToneModel.Bass.No && high <= ToneModel.High.No)
            margin = Math.Min(1 - bass / ToneModel.Bass.No, 1 - high / ToneModel.High.No);
        return new TonePrediction(bass, high, margin * window.Seconds / ToneWindow.MaxFrames);
    }
}

namespace AutoEqualizer.Core.AdaptiveModel;

/// <summary>
/// How much the last seconds look like a lasting excess of bass or highs. All three values go from 0 to 1.
/// They are neither gains nor calibrated probabilities. <c>(0, 0, 0)</c> means the model doesn't know.
/// </summary>
/// <param name="BassExcess">Evidence of too much bass. The model was tuned to be read as "yes" from 0.5.</param>
/// <param name="HighExcess">Evidence of too much treble. Same scale.</param>
/// <param name="Confidence">How far the scores are from the undecided zone, less if there is little history.</param>
public readonly record struct TonePrediction(double BassExcess, double HighExcess, double Confidence);

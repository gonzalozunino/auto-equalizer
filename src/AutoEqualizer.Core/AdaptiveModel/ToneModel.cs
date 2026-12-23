namespace AutoEqualizer.Core.AdaptiveModel;

/// <summary>
/// A logistic regression for one kind of excess, on the lasting ratio of that band to the mids. <paramref name="No"/>
/// is the score up to which the answer is "no"; between it and <see cref="ToneModel.Yes"/> the model is undecided.
/// </summary>
internal sealed record ToneHead(double Bias, double Weight, double No)
{
    public double Score(double lasting) => 1 / (1 + Math.Exp(-(Bias + Weight * lasting)));
}

/// <summary>The learned numbers are in ToneModel.Learned.cs, which the training tool writes.</summary>
internal static partial class ToneModel
{
    /// <summary>The training tool shifts each bias so that this is the score to act on.</summary>
    public const double Yes = 0.5;

    /// <summary>Whether the window is within what the model saw in training.</summary>
    public static bool Covers(in ToneWindow window) =>
        window.Bass >= MinBass && window.Bass <= MaxBass &&
        window.High >= MinHigh && window.High <= MaxHigh;
}

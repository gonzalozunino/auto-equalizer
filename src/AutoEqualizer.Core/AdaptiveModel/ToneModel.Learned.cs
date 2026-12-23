namespace AutoEqualizer.Core.AdaptiveModel;

// Written by tools/adaptive-model (train --per-family 10). Don't edit by hand.
internal static partial class ToneModel
{
    // Bias, weight, highest "no".
    public static readonly ToneHead Bass = new(-0.8478, 1.003, 0.1528);
    public static readonly ToneHead High = new(5.8437, 3.1002, 0.0127);

    // The range of the median ratios in training, on the log scale.
    private const double MinBass = -2.6908, MaxBass = 2.2392;
    private const double MinHigh = -4.8271, MaxHigh = -0.3979;
}

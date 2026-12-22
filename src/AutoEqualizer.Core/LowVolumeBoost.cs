namespace AutoEqualizer.Core;

/// <summary>
/// Raises bass and a touch of treble when the PC's volume is low, because the ear loses those first and
/// quiet music sounds thin. At normal volume the preset is left alone.
/// </summary>
public static class LowVolumeBoost
{
    /// <summary>Windows volume (0 to 1) from which nothing is added.</summary>
    public const double NormalVolume = 0.6;

    /// <summary>Windows volume (0 to 1) at which the whole boost is applied.</summary>
    public const double QuietVolume = 0.1;

    /// <summary>
    /// The whole boost in dB, one per band. Kept moderate: every dB of bass also needs a lower pre-amp to not clip,
    /// which makes voices quieter.
    /// </summary>
    private static readonly double[] FullBoost = [4, 4, 3, 1.5, 0.5, 0, 0, 0, 1, 1];

    /// <summary>
    /// How much of the boost to use, from 0 to 1. Moves in steps of 0.1, so small volume changes
    /// don't rewrite the equalizer's file each time.
    /// </summary>
    public static double AmountFor(double volume)
    {
        if (double.IsNaN(volume)) return 0;
        var amount = (NormalVolume - volume) / (NormalVolume - QuietVolume);
        return Math.Round(Math.Clamp(amount, 0, 1), 1);
    }

    /// <summary>The preset's gains with that much of the boost added.</summary>
    public static double[] Apply(IReadOnlyList<double> gains, double amount) =>
        gains.Select((gain, i) => Math.Clamp(gain + FullBoost[i] * amount, EqPreset.MinGain, EqPreset.MaxGain)).ToArray();
}

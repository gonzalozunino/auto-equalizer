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

    /// <summary>The whole boost in dB, one per band.</summary>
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

    /// <summary>
    /// The preset's gains with that much of the boost added. A band stops rising where it would need a lower pre-amp
    /// than the common loudness allows, so every preset stays as loud as without the boost, and with the same margin
    /// against clipping. Presets that already have a lot of bass get less of it.
    /// </summary>
    public static double[] Apply(IReadOnlyList<double> gains, double amount)
    {
        if (amount <= 0) return gains.ToArray();
        var boosted = gains.Select((gain, i) => Math.Clamp(gain + FullBoost[i] * amount, EqPreset.MinGain, EqPreset.MaxGain)).ToArray();
        // Lowering a band lowers the loudness, which lowers the ceiling a little: a few rounds settle it.
        for (var round = 0; round < 30; round++)
        {
            var ceiling = EqPreset.Create(Genre.Flat, boosted).LoudnessChange - EqPreset.TargetLoudness - EqPreset.SafetyMargin;
            for (var i = 0; i < boosted.Length; i++)
                boosted[i] = Math.Min(boosted[i], Math.Max(gains[i], ceiling));
        }
        return boosted;
    }
}

/// <summary>Remembers the last volume Windows gave, so a read that fails now and then doesn't change the sound.</summary>
public sealed class VolumeMemory
{
    /// <summary>Failed reads in a row after which the volume counts as unknown and nothing is boosted.</summary>
    public const int MaxFailures = 10;

    private double _last = 1; // Unknown counts as full volume: no boost.
    private int _failures;

    /// <summary>A previous output's volume says nothing about the new one.</summary>
    public void Reset()
    {
        _last = 1;
        _failures = 0;
    }

    /// <summary>Takes a new reading (null if it failed) and returns the volume to use, 0 to 1.</summary>
    public double Update(double? reading)
    {
        if (reading is { } volume)
        {
            _failures = 0;
            return _last = volume;
        }
        if (++_failures >= MaxFailures) _last = 1;
        return _last;
    }
}

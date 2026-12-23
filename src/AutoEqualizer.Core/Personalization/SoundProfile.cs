namespace AutoEqualizer.Core.Personalization;

/// <summary>
/// A listener's gentle tone correction for one device: an offset in dB per <see cref="EqBands.Frequencies"/>.
/// It can't change once made, and it can be rebuilt from its version and offsets.
/// </summary>
public sealed class SoundProfile
{
    /// <summary>What the offsets mean. Goes up if a later version of the app reads them differently.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The most a band may be raised or lowered, in dB.</summary>
    public const double MaxOffset = 3;

    /// <summary>The most two neighboring bands may differ, in dB.</summary>
    public const double MaxNeighborJump = 2;

    /// <summary>Checks everything, so data read from a file can be passed as is.</summary>
    /// <exception cref="ArgumentException">The version is unknown, or the offsets aren't ten gentle, smooth values.</exception>
    public SoundProfile(int version, IReadOnlyList<double> offsetsDb)
    {
        if (version != CurrentVersion)
            throw new ArgumentOutOfRangeException(nameof(version), version, "Unknown sound profile version.");
        var offsets = CopyBands(offsetsDb, -MaxOffset, MaxOffset, nameof(offsetsDb));
        for (var i = 1; i < offsets.Length; i++)
            if (Math.Abs(offsets[i] - offsets[i - 1]) > MaxNeighborJump + 1e-9) // 1.1 - (-0.9) is a hair over 2.
                throw new ArgumentException($"Neighboring bands may differ by {MaxNeighborJump} dB at most.", nameof(offsetsDb));
        Version = version;
        OffsetsDb = Array.AsReadOnly(offsets);
    }

    public int Version { get; }

    public IReadOnlyList<double> OffsetsDb { get; }

    /// <summary>True if the profile changes nothing.</summary>
    public bool IsNeutral => OffsetsDb.All(offset => offset == 0);

    /// <summary>
    /// The gains with that much of the correction added, from 0 (none) to 1 (all of it). Use it before
    /// <see cref="LowVolumeBoost.Apply"/> and <see cref="EqPreset.Create"/>, which works out the pre-amp.
    /// </summary>
    public double[] Apply(IReadOnlyList<double> gains, double intensity)
    {
        var result = CopyBands(gains, EqPreset.MinGain, EqPreset.MaxGain, nameof(gains));
        if (!(intensity >= 0 && intensity <= 1)) // Written so that NaN fails too.
            throw new ArgumentOutOfRangeException(nameof(intensity), intensity, "Expected a value from 0 to 1.");
        for (var i = 0; i < result.Length; i++)
            result[i] = Math.Clamp(result[i] + OffsetsDb[i] * intensity, EqPreset.MinGain, EqPreset.MaxGain);
        return result;
    }

    private static double[] CopyBands(IReadOnlyList<double> values, double min, double max, string name)
    {
        ArgumentNullException.ThrowIfNull(values, name);
        var copy = values.ToArray();
        if (copy.Length != EqBands.Count)
            throw new ArgumentException($"Expected {EqBands.Count} values, got {copy.Length}.", name);
        foreach (var value in copy)
            if (!(value >= min && value <= max)) // Written so that NaN fails too.
                throw new ArgumentOutOfRangeException(name, value, $"Expected values from {min} to {max} dB.");
        return copy;
    }
}

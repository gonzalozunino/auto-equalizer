namespace AutoEqualizer.Core.Personalization;

/// <summary>
/// What the user moved by hand on the curve: dB to add to each band of whatever preset plays. It never changes the preset
/// itself. No adjustment is null, never a list of zeros.
/// </summary>
public sealed class EqAdjustment : IEquatable<EqAdjustment>
{
    /// <summary>A preset at one end moved all the way to the other.</summary>
    private const double Limit = EqPreset.MaxGain - EqPreset.MinGain;

    private EqAdjustment(double[] changes) => Changes = changes;

    public IReadOnlyList<double> Changes { get; }

    /// <summary>Null if nothing changes or if these aren't ten usable numbers, as in a settings file edited by hand.</summary>
    public static EqAdjustment? Of(IReadOnlyList<double>? changes)
    {
        if (changes is null || changes.Count != EqBands.Count || !changes.All(double.IsFinite)) return null;
        // Presets and sliders are in tenths of a dB.
        var rounded = changes.Select(db => Math.Clamp(Math.Round(db, 1), -Limit, Limit)).ToArray();
        return rounded.All(db => db == 0) ? null : new EqAdjustment(rounded);
    }

    /// <summary>The same with another change in one band.</summary>
    public static EqAdjustment? With(EqAdjustment? adjustment, int band, double change)
    {
        var changes = adjustment?.Changes.ToArray() ?? new double[EqBands.Count];
        changes[band] = change;
        return Of(changes);
    }

    public double[] Apply(IReadOnlyList<double> gains) =>
        [.. gains.Select((gain, i) => Changes[i] == 0 ? gain : Math.Clamp(Math.Round(gain + Changes[i], 1), EqPreset.MinGain, EqPreset.MaxGain))];

    public bool Equals(EqAdjustment? other) => other is not null && Changes.SequenceEqual(other.Changes);
    public override bool Equals(object? obj) => Equals(obj as EqAdjustment);
    public override int GetHashCode() => Changes.Aggregate(0, HashCode.Combine);
}

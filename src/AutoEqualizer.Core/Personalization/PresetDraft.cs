namespace AutoEqualizer.Core.Personalization;

/// <summary>
/// A preset being edited, as it sounds on one output. What that output learned is part of what the user hears, but it
/// must not end up in the saved preset, which every output uses.
/// </summary>
public sealed class PresetDraft
{
    private readonly double[] _saved;

    internal PresetDraft(Genre? source, IReadOnlyList<double> saved, IReadOnlyList<double> start, IReadOnlyList<double> original)
    {
        Source = source;
        _saved = saved.ToArray();
        Start = start.ToArray();
        Original = original.ToArray();
    }

    /// <summary>The genre whose learned changes this output adds, or null if there is none.</summary>
    public Genre? Source { get; }

    /// <summary>The gains to start editing from.</summary>
    public IReadOnlyList<double> Start { get; }

    /// <summary>The genre's preset as shipped, as it sounds on this output. For Reset.</summary>
    public IReadOnlyList<double> Original { get; }

    /// <summary>The gains to save: a band the user didn't move goes back to its value without what was learned.</summary>
    public double[] ToSave(IReadOnlyList<double> edited) => edited.Select((gain, i) =>
        Same(gain, Start[i]) ? _saved[i]
        : Source is { } genre && Same(gain, Original[i]) ? DefaultPresets.For(genre).Gains[i]
        : gain).ToArray();

    /// <summary>The genre a new preset must remember to keep sounding as it did in the editor, or null if it doesn't need one.</summary>
    public Genre? SourceToSave(IReadOnlyList<double> edited) =>
        ToSave(edited).Zip(edited).Any(p => !Same(p.First, p.Second)) ? Source : null;

    // Gains are in tenths of a dB.
    internal static bool Same(double a, double b) => Math.Abs(a - b) < 0.05;
}

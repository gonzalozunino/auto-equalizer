using System.Globalization;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;

namespace AutoEqualizer.Why;

/// <summary>One line of the explanation: a layer of the sound, or all of them together when <see cref="Kind"/> is null.</summary>
/// <param name="GraphName">The solid curve's name while the graph shows this line.</param>
public sealed record WhyRow(SoundLayerKind? Kind, string Name, string Why, string Effect, string GraphName,
    IReadOnlyList<double> Before, IReadOnlyList<double> After)
{
    public bool SameAs(WhyRow other) =>
        this with { Before = other.Before, After = other.After } == other && Before.SequenceEqual(other.Before) && After.SequenceEqual(other.After);

    internal static IReadOnlyList<WhyRow> From(IReadOnlyList<SoundLayer> layers, AppState state, string presetReason, double volume)
    {
        if (state.HearingBypass)
        {
            var flat = DefaultPresets.For(Genre.Flat).Gains;
            var (name, why, graph) = state.TrueBypass
                ? ("True bypass (0 dB)", "Diagnostic mode: 0 dB preamp without loudness matching", "True bypass (0 dB)")
                : ("Original sound (level-matched A/B)", "Hearing the original sound matched to the same loudness", "Original sound (level-matched A/B)");
            return [new WhyRow(null, name, why, "No change", graph, flat, flat)];
        }
        var rows = layers.Select(layer =>
        {
            var effect = SoundChange.Describe(layer.Before, layer.After);
            var (name, why, graph) = layer.Kind switch
            {
                SoundLayerKind.Preset when state.InCall => ("EQ paused for call", state.AudioContextDetail, "EQ paused for call"),
                SoundLayerKind.Preset when state.SpokenMode => ("Voice clarity", state.AudioContextDetail, "Voice clarity"),
                SoundLayerKind.Preset => ($"{state.GenreName} preset", presetReason, $"{state.GenreName} preset"),
                SoundLayerKind.MySound => ("My Sound", $"Your profile for {state.Output.Name}, at {Percent(state.ProfileIntensity ?? 1)}", "With My Sound"),
                SoundLayerKind.LowVolume => ("Fuller sound at low volume", $"Windows volume is at {Percent(volume)}", "With fuller sound"),
                SoundLayerKind.Song when state.EasingIsPrevious => ("Last song", "Its change stays until this song's genre is found", "Eased for the last song"),
                SoundLayerKind.Song => ("This song", state.Easing?.Reason ?? "", "Eased for this song"),
                SoundLayerKind.SongFix when state.FixIsPrevious => ("Last song", "Its change stays until this song's genre is found", "Changed for the last song"),
                SoundLayerKind.SongFix => ("Your change", "You asked Sound Assistant, only for this song", "Changed for this song"),
                SoundLayerKind.Adjustment => ("Your adjustment", "You moved the curve. It stays on with every song until you reset it", "With your adjustment"),
                _ => ("Your session", state.Session?.Phrase ?? "", "With your session"),
            };
            if (layer.Kind == SoundLayerKind.Song) effect = state.Easing?.Changes(" · ") ?? "";
            if (layer.Kind == SoundLayerKind.SongFix) effect = state.Fix?.Label ?? "";
            if (layer.Kind == SoundLayerKind.Session && state.Session is { } session)
            {
                effect = session.Suggestion.Description.Replace("  ", " "); // What the assistant said it would do.
                if (session.Intensity < 1) why += $", at {Percent(session.Intensity)}";
            }
            return new WhyRow(layer.Kind, name, why, effect, graph, layer.Before, layer.After);
        }).ToList();
        if (rows.Count < 2) return rows;
        IReadOnlyList<double> original = layers[0].Before, result = layers[^1].After;
        rows.Add(new WhyRow(null, "What you hear", "Everything above, added up", SoundChange.Describe(original, result), "What you hear", original, result));
        return rows;
    }

    private static string Percent(double share) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(share * 100)}%");
}

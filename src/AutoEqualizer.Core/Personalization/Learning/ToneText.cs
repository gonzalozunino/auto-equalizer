using System.Globalization;

namespace AutoEqualizer.Core.Personalization.Learning;

/// <summary>How tones are written for the user.</summary>
public static class ToneText
{
    /// <summary>For example "more bass".</summary>
    public static string Describe(Tone tone) => $"{(tone.Direction > 0 ? "more" : "less")} {tone.Region.ToString().ToLowerInvariant()}";

    /// <summary>For example "more bass, less mids and more treble".</summary>
    public static string Describe(IEnumerable<Tone> tones) => Join(tones.Select(Describe));

    /// <summary>For example "up to +0.5 dB · learned from Rock · not confirmed yet".</summary>
    public static string Detail(LearnedPreference preference)
    {
        var source = $"learned from {preference.Genre.DisplayName()}";
        if (preference.ShiftDb is not { } shift) return $"{source} · not in use, your latest edits say the opposite";
        var amount = shift.ToString("+0.0;−0.0;0.0", CultureInfo.InvariantCulture);
        return $"up to {amount} dB · {source}{(preference.Confirmed ? "" : " · not confirmed yet")}";
    }

    /// <summary>With a capital, to start a sentence.</summary>
    public static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    internal static string Join(IEnumerable<string> parts)
    {
        var all = parts.ToArray();
        return all.Length < 2 ? string.Concat(all) : $"{string.Join(", ", all[..^1])} and {all[^1]}";
    }
}

namespace AutoEqualizer.Core.Listening;

/// <summary>One of the six parts of the sound that the app tells the user about.</summary>
/// <param name="More">Said of a song that has more of it than most.</param>
/// <param name="Less">Said of a song that has less of it than most.</param>
public sealed record SongZone(string Name, string Range, double From, double To, string Meaning, string More, string Less)
{
    public static IReadOnlyList<SongZone> All { get; } =
    [
        new("Sub", "20–60 Hz", 20, 60, "The rumble you feel more than hear. Small speakers can barely play it.", "Deep bass", "Little deep bass"),
        new("Bass", "60–250 Hz", 60, 250, "Kick drum and bass guitar. It gives the song its weight.", "Strong bass", "Light bass"),
        new("Low mids", "250–500 Hz", 250, 500, "Body and warmth. Too much here sounds boxy or muddy.", "Warm", "Lean"),
        new("Mids", "500 Hz–2 kHz", 500, 2000, "Where most voices and guitars are. The app can't tell which one it hears.", "Prominent mids", "Recessed mids"),
        new("Presence", "2–6 kHz", 2000, 6000, "Makes words clear. With less of it, voices and instruments sound further back. Too much gets tiring.", "Crisp", "Soft detail"),
        new("Brilliance", "6–20 kHz", 6000, 20000, "Cymbals, air and the sharp part of an “s”.", "Bright", "Dark"),
    ];

    /// <summary>Songs differ by a few dB from each other, so less than this is nothing to point out.</summary>
    public const double Noticeable = 3;
    public const double Large = 6;

    /// <summary>How the song compares with typical music, in words.</summary>
    public static string Describe(double db) => Math.Abs(db) < Noticeable ? "Typical"
        : (Math.Abs(db) >= Large, db > 0) switch
        {
            (true, true) => "Much more",
            (true, false) => "Much less",
            (false, true) => "More",
            _ => "Less",
        };
}

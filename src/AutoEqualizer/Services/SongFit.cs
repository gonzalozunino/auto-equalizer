using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.Services;

public enum FitKind
{
    /// <summary>Nothing to say: no reading, or the sound in use isn't the preset of the song's genre.</summary>
    None,
    /// <summary>There is a reading, but it's too short to compare.</summary>
    Early,
    NoGenre,
    Fits,
    /// <summary>The song already has a lot of what the preset adds.</summary>
    Offer,
    Eased,
    /// <summary>The user preferred the preset as it is.</summary>
    Kept,
    /// <summary>Sound Assistant changed something for this song, so there's nothing to offer on top.</summary>
    Changed,
}

/// <summary>How the playing song compares with others of its genre, and what that means for the preset.</summary>
/// <param name="Ease">What the preset gives back. Only with an offer or an answer to it.</param>
/// <param name="Fix">What Sound Assistant changed, in a few words.</param>
/// <param name="Unusual">Some part of the song is outside its genre's range, even if there's nothing to ease.</param>
public sealed record SongFit(FitKind Kind, Genre Genre = Genre.Flat, PresetEase? Ease = null, bool Unusual = false, string Fix = "")
{
    /// <summary>Eased without asking.</summary>
    public bool Auto { get; init; }

    /// <summary>The user chose it in a blind test that isn't over, so nothing may tell which one it was.</summary>
    public bool Blind { get; init; }

    /// <summary>With <see cref="FitKind.NoGenre"/>: iTunes couldn't be asked.</summary>
    public bool LookupFailed { get; init; }

    public static SongFit None { get; } = new(FitKind.None);

    /// <summary>Compares a reading that is long enough.</summary>
    /// <param name="choice">What the user answered for this song and genre, or null.</param>
    public static SongFit Of(Genre genre, IReadOnlyList<double> gains, SongReading reading, EaseChoice? choice = null)
    {
        if (GenreRange.For(genre) is not { } ranges) return None;
        var ease = GenreRange.Ease(genre, gains, reading.Zones);
        var unusual = ranges.Where((r, i) => reading.Zones[i] < r.Low || reading.Zones[i] > r.High).Any();
        return new SongFit(ease is null ? FitKind.Fits : choice switch
        {
            EaseChoice.Ease => FitKind.Eased,
            EaseChoice.Keep => FitKind.Kept,
            _ => FitKind.Offer,
        }, genre, ease, unusual);
    }

    /// <summary>The usual range of each zone, when the song is compared with it.</summary>
    public IReadOnlyList<(double Low, double High)>? Ranges =>
        Kind is FitKind.Fits or FitKind.Offer or FitKind.Eased or FitKind.Kept or FitKind.Changed ? GenreRange.For(Genre) : null;

    public bool SameAs(SongFit other) => Kind == other.Kind && Genre == other.Genre && Unusual == other.Unusual && Fix == other.Fix && Auto == other.Auto && Blind == other.Blind && LookupFailed == other.LookupFailed &&
        (Ease is null ? other.Ease is null : other.Ease is not null && Ease.Cuts.SequenceEqual(other.Ease.Cuts) &&
            Ease.Added.SequenceEqual(other.Ease.Added) && Ease.Change.SequenceEqual(other.Ease.Change));

    /// <summary>For the line under the artist: "Deep bass · Ease it?". Null if there's nothing to add there.</summary>
    public string? Label => Kind switch
    {
        _ when Blind => $"{SongZone.All[Biggest].More} · Blind pick",
        FitKind.Eased when Auto => $"{SongZone.All[Biggest].More} · Eased automatically",
        FitKind.Offer => $"{SongZone.All[Biggest].More} · Ease it?",
        FitKind.Eased => $"{SongZone.All[Biggest].More} · Eased",
        FitKind.Changed => $"{Fix}, for this song",
        _ => null,
    };

    public string Title => Kind switch
    {
        _ when Blind => "Your blind pick is on for this song",
        FitKind.Early => $"Comparing with {Songs}…",
        FitKind.NoGenre when LookupFailed => "Couldn't reach iTunes to find the genre",
        FitKind.NoGenre => "No genre found for this song",
        FitKind.Fits when Unusual => $"The {Preset} preset fits this song",
        FitKind.Fits => $"In the usual range for {Songs}",
        FitKind.Offer => $"More {Parts} than most {Songs} songs",
        FitKind.Eased => $"Eased {(Auto ? "automatically" : "for this song")}: {Changes(", ")}",
        FitKind.Changed => $"Changed for this song: {Fix.Replace(" · ", ", ").ToLowerInvariant()}",
        FitKind.Kept => $"Keeping the {Preset} preset for this song",
        _ => "",
    };

    public string Text(bool remembers) => Kind switch
    {
        _ when Blind => "You’ll see which one it was when the test ends.",
        FitKind.Eased when Auto => $"{Reason}.",
        FitKind.Early => "It needs about a minute of the song to be sure.",
        FitKind.NoGenre => "There's nothing to compare it with, so Default stays.",
        FitKind.Fits when Unusual => "It's different from most, but the preset doesn't add more of that.",
        FitKind.Fits => $"Nothing to change. The {Preset} preset stays as it is.",
        FitKind.Offer => $"The {Preset} preset adds {Span(Eased.Select(i => Ease!.Added[i]))} dB on top. Easing it takes {Span(Eased.Select(i => Ease!.Cuts[i]))} dB back.",
        FitKind.Eased when remembers => $"Next time it starts this way. The {Preset} preset stays the same for other songs.",
        FitKind.Eased => $"Only while it plays. The {Preset} preset stays the same for other songs.",
        FitKind.Changed => "Ask Sound Assistant the same question to adjust it or undo it.",
        FitKind.Kept when remembers => "It won't ask again for this song.",
        _ => "",
    };

    /// <summary>What the button does.</summary>
    public string Action => Ease is null || Eased.All(i => i < 2) ? "Ease the bass" : Eased.All(i => i == 5) ? "Ease the treble" : "Ease the preset";

    /// <summary>Why the preset is different for this song.</summary>
    public string Reason => $"It already has more {Parts} than most {Songs} songs";

    public string Changes(string separator) => string.Join(separator, Eased.Select(i => $"{SongZone.All[i].Name} −{Number(Ease!.Cuts[i])} dB"));

    private IEnumerable<int> Eased => Enumerable.Range(0, SongZone.All.Count).Where(i => Ease is not null && Math.Round(Ease.Cuts[i], 1) > 0);

    private int Biggest => Eased.MaxBy(i => Ease!.Cuts[i]);

    private string Parts
    {
        get
        {
            var zones = Eased.ToList();
            if (zones.Contains(0) && zones.Contains(1)) zones.Remove(Ease!.Cuts[0] >= Ease.Cuts[1] ? 1 : 0); // One thing to say, not two.
            var names = zones.OrderByDescending(i => Ease!.Cuts[i]).Take(2).Order()
                .Select(i => i switch { 0 => "deep bass", 5 => "treble", _ => SongZone.All[i].Name.ToLowerInvariant() });
            return string.Join(" and ", names);
        }
    }

    private string Preset => Genre.DisplayName();

    /// <summary>The genre in the middle of a sentence.</summary>
    public string Songs => Genre.InSentence();

    private static string Number(double db) => db.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    private static string Span(IEnumerable<double> db)
    {
        var values = db.ToList();
        var (low, high) = (Number(values.Min()), Number(values.Max()));
        return low == high ? low : $"{low} to {high}";
    }
}

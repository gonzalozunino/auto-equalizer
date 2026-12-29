namespace AutoEqualizer.Core;

/// <summary>A genre label from an online source, with how much that source trusts it (0 to 1).</summary>
public sealed record GenreTag(string Name, double Weight = 1);

/// <summary>Maps detailed genre labels ("thrash metal", "Rap/Hip Hop", "rock nacional") to the app's broad genres.</summary>
public static class GenreClassifier
{
    // Checked in order; the first rule with a matching keyword wins for that label.
    // Specific families come before broad ones, so "pop rock" is Rock and "latin pop" is Latin.
    private static readonly (Genre Genre, string[] Keywords)[] Rules =
    [
        (Genre.Metal, ["metal", "grindcore", "djent", "deathcore", "doom", "sludge", "nu-metal"]),
        (Genre.Rock, ["rock", "punk", "grunge", "alternative", "new wave", "shoegaze", "emo", "post-hardcore"]),
        (Genre.HipHop, ["hip hop", "hip-hop", "hiphop", "rap", "trap", "drill", "grime", "boom bap"]),
        (Genre.Latin, ["latin", "reggaeton", "reggaetón", "salsa", "cumbia", "bachata", "tango", "samba", "bossa nova",
                       "merengue", "música tropical", "flamenco", "mpb", "brazilian", "urbano", "corrido", "mexicana", "mariachi", "ranchera", "dembow"]),
        (Genre.RnB, ["r&b", "rnb", "rhythm and blues", "soul", "funk", "motown", "disco", "gospel"]),
        (Genre.Jazz, ["jazz", "bebop", "swing", "blues", "big band", "fusion"]),
        (Genre.Classical, ["classical", "orchestra", "symphon", "baroque", "opera", "romantic era",
                           "soundtrack", "film score", "films/games", "contemporary classical", "minimalism"]),
        (Genre.Pop, ["pop", "boy band", "girl group", "schlager", "eurovision"]),
        (Genre.Electronic, ["electro", "edm", "house", "techno", "trance", "dubstep", "drum and bass", "drum & bass",
                            "dnb", "dance", "synth", "ambient", "idm", "garage", "breakbeat", "hardstyle", "downtempo",
                            "chillout", "lo-fi", "lofi", "electronic", "electronica"]),
        (Genre.Acoustic, ["folk", "acoustic", "singer-songwriter", "singer/songwriter", "singer & songwriter", "country", "bluegrass",
                          "americana", "unplugged"]),
    ];

    // Used to break ties: a more distinctive sound wins over a broader one.
    private static readonly Genre[] TieBreak =
    [
        Genre.Metal, Genre.HipHop, Genre.Electronic, Genre.Classical, Genre.Jazz,
        Genre.Latin, Genre.RnB, Genre.Acoustic, Genre.Rock, Genre.Pop,
    ];

    /// <summary>Returns the broad genre for one label, or null if it doesn't match any.</summary>
    public static Genre? Classify(string label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        var l = label.ToLowerInvariant();
        foreach (var (genre, keywords) in Rules)
            if (keywords.Any(k => l.Contains(k)))
                return genre;
        return null;
    }

    /// <summary>Scores every label and returns the best genre, or null if none of them is recognised.</summary>
    public static Genre? Classify(IEnumerable<GenreTag> tags)
    {
        var scores = new Dictionary<Genre, double>();
        foreach (var tag in tags)
        {
            if (Classify(tag.Name) is { } g)
                scores[g] = scores.GetValueOrDefault(g) + Math.Max(0, tag.Weight);
        }
        if (scores.Count == 0) return null;

        var best = scores.Values.Max();
        return TieBreak.First(g => scores.TryGetValue(g, out var s) && Math.Abs(s - best) < 1e-9);
    }
}

namespace AutoEqualizer.Core;

/// <summary>The broad genres the app switches between.</summary>
public enum Genre
{
    Flat,
    Rock,
    Metal,
    Pop,
    HipHop,
    Electronic,
    Jazz,
    Classical,
    Acoustic,
    Latin,
    RnB,
}

public static class GenreInfo
{
    public static string DisplayName(this Genre genre) => genre switch
    {
        Genre.HipHop => "Hip-hop",
        Genre.RnB => "R&B / Soul",
        Genre.Electronic => "Electronic",
        _ => genre.ToString(),
    };

    /// <summary>The genre's music in the middle of a sentence: "other rock songs".</summary>
    public static string InSentence(this Genre genre) => genre switch
    {
        Genre.RnB => "R&B",
        Genre.Latin => "Latin",
        _ => genre.DisplayName().ToLowerInvariant(),
    };

    /// <summary>Genres offered to the user, in display order (Flat last).</summary>
    public static IReadOnlyList<Genre> All { get; } =
    [
        Genre.Rock, Genre.Metal, Genre.Pop, Genre.HipHop, Genre.Electronic,
        Genre.Jazz, Genre.Classical, Genre.Acoustic, Genre.Latin, Genre.RnB, Genre.Flat,
    ];
}

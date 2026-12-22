namespace AutoEqualizer.Core;

public enum ChoiceScope
{
    Song,
    Artist,
}

/// <summary>A genre the user set by hand for the playing song or its artist.</summary>
public sealed record GenreChoice(Genre Genre, ChoiceScope Scope);

/// <summary>
/// Remembers the genres the user corrected. Auto uses them instead of looking the song up.
/// A choice for the song wins over one for its artist. If a change can't be saved, it throws and nothing changes.
/// </summary>
public sealed class GenreChoices
{
    private readonly string? _path;
    private Dictionary<string, Genre> _songs = new();
    private Dictionary<string, Genre> _artists = new();

    public GenreChoices(string? path = null)
    {
        _path = path;
        if (path is null || JsonFile.Load<Data>(path) is not { } data) return;
        _songs = Parse(data.Songs);
        _artists = Parse(data.Artists);
    }

    /// <summary>The choice in effect: the song's own, else its artist's.</summary>
    public GenreChoice? For(TrackInfo track) => For(track, ChoiceScope.Song) ?? For(track, ChoiceScope.Artist);

    /// <summary>The choice made for exactly this song, or for exactly its artist.</summary>
    public GenreChoice? For(TrackInfo track, ChoiceScope scope)
    {
        var found = scope == ChoiceScope.Song
            ? _songs.TryGetValue(track.CacheKey, out var genre)
            : _artists.TryGetValue(ArtistKey(track), out genre);
        return found ? new GenreChoice(genre, scope) : null;
    }

    /// <summary>Remembers the genre. Choosing for the artist replaces this song's own choice, so it takes effect here too.</summary>
    public void Set(TrackInfo track, Genre genre, ChoiceScope scope)
    {
        var (songs, artists) = Copy();
        if (scope == ChoiceScope.Song || ArtistKey(track).Length == 0) songs[track.CacheKey] = genre;
        else
        {
            artists[ArtistKey(track)] = genre;
            songs.Remove(track.CacheKey);
        }
        Save(songs, artists);
    }

    /// <summary>Forgets the song's choice or the artist's, and leaves the other one alone.</summary>
    public void Forget(TrackInfo track, ChoiceScope scope)
    {
        var (songs, artists) = Copy();
        if (scope == ChoiceScope.Song) songs.Remove(track.CacheKey);
        else artists.Remove(ArtistKey(track));
        Save(songs, artists);
    }

    /// <summary>Returns an action that puts everything back as it is now.</summary>
    public Action Snapshot()
    {
        var (songs, artists) = (_songs, _artists); // Changes replace these, they never edit them.
        return () => Save(songs, artists);
    }

    private (Dictionary<string, Genre> Songs, Dictionary<string, Genre> Artists) Copy() => (new(_songs), new(_artists));

    private static string ArtistKey(TrackInfo track) => track.PrimaryArtist.ToLowerInvariant();

    private void Save(Dictionary<string, Genre> songs, Dictionary<string, Genre> artists)
    {
        if (_path is not null) JsonFile.Save(_path, new Data(ToNames(songs), ToNames(artists)));
        (_songs, _artists) = (songs, artists);
    }

    private static Dictionary<string, string> ToNames(Dictionary<string, Genre> d) => d.ToDictionary(e => e.Key, e => e.Value.ToString());

    private static Dictionary<string, Genre> Parse(Dictionary<string, string>? names)
    {
        var result = new Dictionary<string, Genre>();
        foreach (var (key, name) in names ?? [])
            if (Enum.TryParse<Genre>(name, out var genre) && GenreInfo.All.Contains(genre)) result[key] = genre;
        return result;
    }

    private sealed record Data(Dictionary<string, string>? Songs, Dictionary<string, string>? Artists);
}

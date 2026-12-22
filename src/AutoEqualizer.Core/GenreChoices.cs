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
/// A choice for the song wins over one for its artist.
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

    public GenreChoice? For(TrackInfo track)
    {
        if (_songs.TryGetValue(track.CacheKey, out var song)) return new GenreChoice(song, ChoiceScope.Song);
        if (ArtistKey(track) is { Length: > 0 } key && _artists.TryGetValue(key, out var artist))
            return new GenreChoice(artist, ChoiceScope.Artist);
        return null;
    }

    /// <summary>Remembers the genre. Choosing for the artist replaces this song's own choice, so it takes effect here too.</summary>
    public void Set(TrackInfo track, Genre genre, ChoiceScope scope)
    {
        if (scope == ChoiceScope.Song || ArtistKey(track).Length == 0) _songs[track.CacheKey] = genre;
        else
        {
            _artists[ArtistKey(track)] = genre;
            _songs.Remove(track.CacheKey);
        }
        Save();
    }

    /// <summary>Forgets what was set for this song and for its artist.</summary>
    public void Forget(TrackInfo track)
    {
        _songs.Remove(track.CacheKey);
        _artists.Remove(ArtistKey(track));
        Save();
    }

    /// <summary>Returns an action that puts everything back as it is now.</summary>
    public Action Snapshot()
    {
        var (songs, artists) = (new Dictionary<string, Genre>(_songs), new Dictionary<string, Genre>(_artists));
        return () =>
        {
            (_songs, _artists) = (new Dictionary<string, Genre>(songs), new Dictionary<string, Genre>(artists));
            Save();
        };
    }

    private static string ArtistKey(TrackInfo track) => track.PrimaryArtist.ToLowerInvariant();

    private void Save()
    {
        if (_path is not null) JsonFile.Save(_path, new Data(ToNames(_songs), ToNames(_artists)));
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

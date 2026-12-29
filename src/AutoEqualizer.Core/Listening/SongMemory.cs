namespace AutoEqualizer.Core.Listening;

/// <summary>What the user answered when the app offered to ease the preset for a song.</summary>
public enum EaseChoice
{
    Ease,
    Keep,
}

/// <param name="Choice">The answer, or null if there wasn't one. It only counts for <paramref name="Genre"/>.</param>
public sealed record RememberedSong(SongReading Reading, EaseChoice? Choice = null, Genre? Genre = null);

/// <summary>
/// Remembers what the app measured in each song, so next time it knows it from the start. It holds names and totals, never
/// audio, and stays on this PC. If a change can't be saved, it throws and nothing changes.
/// </summary>
public sealed class SongMemory
{
    /// <summary>The songs that were added first make room for new ones, and those with an answer go last.</summary>
    internal const int Limit = 2000;

    private readonly string? _path;
    private List<KeyValuePair<string, RememberedSong>> _songs = [];

    public SongMemory(string? path = null)
    {
        _path = path;
        if (path is null) return;
        foreach (var data in JsonFile.Load<List<Data?>>(path) ?? [])
            if (data?.Read() is { } song) _songs.Add(new(data.Song!, song));
        _songs = _songs.GroupBy(s => s.Key).Select(s => s.Last()).ToList();
        MakeRoom(_songs);
    }

    public int Count => _songs.Count;

    public RememberedSong? For(TrackInfo track)
    {
        var key = Key(track);
        return _songs.FirstOrDefault(s => s.Key == key).Value;
    }

    public void Set(TrackInfo track, RememberedSong song)
    {
        var key = Key(track);
        var songs = _songs.Where(s => s.Key != key).Append(new(key, song)).ToList();
        MakeRoom(songs);
        Save(songs);
    }

    public void Clear()
    {
        if (File.Exists(_path)) File.Delete(_path);
        _songs = [];
    }

    private static void MakeRoom(List<KeyValuePair<string, RememberedSong>> songs)
    {
        while (songs.Count > Limit)
        {
            var spare = songs.FindIndex(0, songs.Count - 1, s => s.Value.Choice is null); // Never the newest.
            songs.RemoveAt(Math.Max(0, spare));
        }
    }

    /// <summary>Another album is another recording.</summary>
    private static string Key(TrackInfo track) => $"{track.CacheKey}|{track.Album.Trim().ToLowerInvariant()}";

    private void Save(List<KeyValuePair<string, RememberedSong>> songs)
    {
        if (_path is not null) JsonFile.Save(_path, songs.Select(s => Data.From(s.Key, s.Value)).ToList(), indented: false);
        _songs = songs;
    }

    private sealed record Data(string? Song, double[]? Bands, double[]? Zones, double Peaks, double? Contrast, double Seconds, string? Choice, string? Genre)
    {
        public static Data From(string key, RememberedSong song) => new(key, Round(song.Reading.Bands), Round(song.Reading.Zones),
            Math.Round(song.Reading.PeakOverLoudness, 1), song.Reading.Contrast is { } c ? Math.Round(c, 1) : null,
            Math.Round(song.Reading.Seconds), song.Choice?.ToString(), song.Genre?.ToString());

        /// <summary>Null if the file was damaged or edited into something that can't be used.</summary>
        public RememberedSong? Read()
        {
            if (string.IsNullOrEmpty(Song) || Bands?.Length != EqBands.Count || Zones?.Length != SongZone.All.Count || !(Seconds > 0)) return null;
            EaseChoice? choice = Enum.TryParse<EaseChoice>(Choice, out var c) && Enum.IsDefined(c) ? c : null;
            Genre? genre = Enum.TryParse<Genre>(Genre, out var g) && Enum.IsDefined(g) ? g : null;
            if (choice is null || genre is null) (choice, genre) = (null, null);
            return new RememberedSong(new SongReading(Bands, Zones, Peaks, Contrast, Seconds), choice, genre);
        }

        private static double[] Round(IReadOnlyList<double> values) => values.Select(v => Math.Round(v, 1)).ToArray();
    }
}

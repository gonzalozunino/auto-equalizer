using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core.Listening;

/// <summary>What the user answered when the app offered to ease the preset for a song.</summary>
public enum EaseChoice
{
    Ease,
    Keep,
}

/// <param name="Choice">The answer, or null if there wasn't one. It only counts for <paramref name="Genre"/>.</param>
public sealed record RememberedSong(SongReading Reading, EaseChoice? Choice = null, Genre? Genre = null)
{
    /// <summary>What the user asked Sound Assistant to change in it, at most once for each preset.</summary>
    public IReadOnlyList<SongFix> Fixes { get; init; } = [];

    /// <summary>The song as the player shows it, and the genre it was compared with. Null if that isn't known.</summary>
    public SongName? Name { get; init; }
}

/// <summary>What it takes to show a remembered song and compare it again while another one plays.</summary>
public sealed record SongName(string Title, string Artist, Genre Genre);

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

    /// <summary>The songs, those that were measured or answered last first.</summary>
    public IEnumerable<(string Key, RememberedSong Song)> Latest => Enumerable.Reverse(_songs).Select(s => (s.Key, s.Value));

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
            var spare = songs.FindIndex(0, songs.Count - 1, s => s.Value is { Choice: null, Fixes.Count: 0 }); // Never the newest.
            songs.RemoveAt(Math.Max(0, spare));
        }
    }

    /// <summary>Another album is another recording.</summary>
    public static string Key(TrackInfo track) => $"{track.CacheKey}|{track.Album.Trim().ToLowerInvariant()}";

    private void Save(List<KeyValuePair<string, RememberedSong>> songs)
    {
        if (_path is not null) JsonFile.Save(_path, songs.Select(s => Data.From(s.Key, s.Value)).ToList(), indented: false);
        _songs = songs;
    }

    private sealed record Data(string? Song, double[]? Bands, double[]? Zones, double Peaks, double? Contrast, double Seconds, string? Choice, string? Genre,
        double[]? Detail = null, FixData?[]? Fixes = null, string? Title = null, string? Artist = null, string? Heard = null)
    {
        public static Data From(string key, RememberedSong song) => new(key, Round(song.Reading.Bands), Round(song.Reading.Zones),
            Math.Round(song.Reading.PeakOverLoudness, 1), song.Reading.Contrast is { } c ? Math.Round(c, 1) : null,
            Math.Round(song.Reading.Seconds), song.Choice?.ToString(), song.Genre?.ToString(),
            song.Reading.Detail is { } detail ? Round(detail) : null, song.Fixes.Count > 0 ? [.. song.Fixes.Select(FixData.From)] : null,
            song.Name?.Title, song.Name?.Artist, song.Name?.Genre.ToString());

        /// <summary>Null if the file was damaged or edited into something that can't be used.</summary>
        public RememberedSong? Read()
        {
            if (string.IsNullOrEmpty(Song) || Bands?.Length != EqBands.Count || Zones?.Length != SongZone.All.Count || !(Seconds > 0)) return null;
            EaseChoice? choice = Enum.TryParse<EaseChoice>(Choice, out var c) && Enum.IsDefined(c) ? c : null;
            Genre? genre = Enum.TryParse<Genre>(Genre, out var g) && Enum.IsDefined(g) ? g : null;
            if (choice is null || genre is null) (choice, genre) = (null, null);
            var detail = Detail?.Length == SongReading.DetailHz.Count ? Detail : null;
            return new RememberedSong(new SongReading(Bands, Zones, Peaks, Contrast, Seconds) { Detail = detail }, choice, genre)
            {
                Fixes = [.. (Fixes ?? []).Select(f => f?.Read()).OfType<SongFix>().DistinctBy(f => f.Preset)],
                Name = !string.IsNullOrEmpty(Title) && Enum.TryParse<Genre>(Heard, out var heard) && Enum.IsDefined(heard)
                    ? new SongName(Title, Artist ?? "", heard) : null,
            };
        }

        private static double[] Round(IReadOnlyList<double> values) => values.Select(v => Math.Round(v, 1)).ToArray();
    }

    private sealed record FixData(string? Preset, PartData? Low, PartData? High)
    {
        public static FixData From(SongFix fix) => new(fix.Preset, PartData.From(fix.Low), PartData.From(fix.High));

        public SongFix? Read()
        {
            var fix = new SongFix(Preset ?? "", Low?.Read(low: true), High?.Read(low: false));
            return fix.Preset.Length == 0 || fix is { Low: null, High: null } ? null : fix;
        }
    }

    /// <param name="Filters">The frequency, the gain and the Q of each peak filter.</param>
    private sealed record PartData(string? Topic, double[]?[]? Filters)
    {
        public static PartData? From(SongFixPart? part) =>
            part is null ? null : new(part.Topic.ToString(), [.. part.Filters.Select(f => new[] { f.Fc, f.GainDb, f.Q })]);

        public SongFixPart? Read(bool low)
        {
            if (!Enum.TryParse<SongTopic>(Topic, out var topic) || !Enum.IsDefined(topic) || topic.IsLow() != low ||
                Filters is not { Length: > 0 and <= SongFix.MaxFilters }) return null;
            var filters = new List<PeqFilter>();
            foreach (var f in Filters)
            {
                // Only what the assistant could have made.
                if (f is not [>= 20 and <= PeqFilter.MaxFc, >= -SongFix.MaxCut and < 0, >= 0.5 and <= 5]) return null;
                filters.Add(new PeqFilter(FilterType.Peak, f[0], f[1], f[2]));
            }
            return new SongFixPart(topic, filters);
        }
    }
}

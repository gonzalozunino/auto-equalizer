using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core;

/// <summary>An online service that can say which genres a song or artist belongs to.</summary>
public interface IGenreSource
{
    string Name { get; }
    Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct);
}

/// <summary>Deezer's free public API: finds the song, then reads its album's genres. No key needed.</summary>
public sealed class DeezerGenreSource(HttpClient http) : IGenreSource
{
    public string Name => "Deezer";

    public async Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct)
    {
        var q = $"artist:\"{Escape(track.PrimaryArtist)}\" track:\"{Escape(track.Title)}\"";
        var search = await http.GetFromJsonAsync<DeezerSearch>(
            $"https://api.deezer.com/search?limit=1&q={Uri.EscapeDataString(q)}", ct);
        var albumId = search?.Data?.FirstOrDefault()?.Album?.Id;

        if (albumId is null)
        {
            // Song titles from Spotify often carry extras like "- Remastered 2009"; retry with the artist only.
            var byArtist = await http.GetFromJsonAsync<DeezerSearch>(
                $"https://api.deezer.com/search?limit=1&q={Uri.EscapeDataString($"artist:\"{Escape(track.PrimaryArtist)}\"")}", ct);
            albumId = byArtist?.Data?.FirstOrDefault()?.Album?.Id;
        }
        if (albumId is null) return [];

        var album = await http.GetFromJsonAsync<DeezerAlbum>($"https://api.deezer.com/album/{albumId}", ct);
        return album?.Genres?.Data?.Where(g => !string.IsNullOrWhiteSpace(g.Name))
                   .Select(g => new GenreTag(g.Name!, 1)).ToList()
               ?? [];
    }

    private static string Escape(string s) => s.Replace("\"", "");

    private sealed record DeezerSearch([property: JsonPropertyName("data")] List<DeezerTrack>? Data);
    private sealed record DeezerTrack([property: JsonPropertyName("album")] DeezerRef? Album);
    private sealed record DeezerRef([property: JsonPropertyName("id")] long Id);
    private sealed record DeezerAlbum([property: JsonPropertyName("genres")] DeezerGenreList? Genres);
    private sealed record DeezerGenreList([property: JsonPropertyName("data")] List<DeezerGenre>? Data);
    private sealed record DeezerGenre([property: JsonPropertyName("name")] string? Name);
}

/// <summary>MusicBrainz's free API: community genre tags for the artist. No key needed, max one request a second.</summary>
public sealed class MusicBrainzGenreSource(HttpClient http) : IGenreSource
{
    private static readonly SemaphoreSlim RateLimit = new(1, 1);
    private static DateTime _lastCall = DateTime.MinValue;

    public string Name => "MusicBrainz";

    public async Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct)
    {
        var query = Uri.EscapeDataString($"artist:\"{track.PrimaryArtist.Replace("\"", "")}\"");
        var search = await GetAsync<MbSearch>($"https://musicbrainz.org/ws/2/artist/?fmt=json&limit=1&query={query}", ct);
        var artist = search?.Artists?.FirstOrDefault();
        if (artist is null || artist.Score < 80) return [];

        var tags = (artist.Genres ?? []).Concat(artist.Tags ?? []).ToList();
        if (tags.Count == 0 && artist.Id is not null)
        {
            var full = await GetAsync<MbArtist>($"https://musicbrainz.org/ws/2/artist/{artist.Id}?fmt=json&inc=genres+tags", ct);
            tags = (full?.Genres ?? []).Concat(full?.Tags ?? []).ToList();
        }
        return ToWeightedTags(tags);
    }

    /// <summary>Weights each tag by its votes relative to the most-voted one, keeping the top few.</summary>
    internal static IReadOnlyList<GenreTag> ToWeightedTags(IEnumerable<MbTag> tags)
    {
        var merged = tags.Where(t => !string.IsNullOrWhiteSpace(t.Name))
            .GroupBy(t => t.Name!.ToLowerInvariant())
            .Select(g => (Name: g.Key, Count: g.Max(t => t.Count)))
            .Where(t => t.Count > 0)
            .OrderByDescending(t => t.Count)
            .Take(8)
            .ToList();
        if (merged.Count == 0) return [];
        double top = merged[0].Count;
        return merged.Select(t => new GenreTag(t.Name, t.Count / top)).ToList();
    }

    private async Task<T?> GetAsync<T>(string url, CancellationToken ct)
    {
        await RateLimit.WaitAsync(ct);
        try
        {
            var wait = _lastCall.AddSeconds(1.1) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            _lastCall = DateTime.UtcNow;
            return await http.GetFromJsonAsync<T>(url, ct);
        }
        finally
        {
            RateLimit.Release();
        }
    }

    internal sealed record MbSearch([property: JsonPropertyName("artists")] List<MbArtist>? Artists);

    internal sealed record MbArtist(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("tags")] List<MbTag>? Tags,
        [property: JsonPropertyName("genres")] List<MbTag>? Genres);

    internal sealed record MbTag(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("count")] int Count);
}

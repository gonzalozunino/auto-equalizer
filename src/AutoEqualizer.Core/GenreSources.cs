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
            // MusicBrainz answers 503 when busy or when we're too fast; back off and retry a couple of times.
            for (var attempt = 0; ; attempt++)
            {
                _lastCall = DateTime.UtcNow;
                using var response = await http.GetAsync(url, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable && attempt < 2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1.5 * (attempt + 1)), ct);
                    continue;
                }
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadFromJsonAsync<T>(ct);
            }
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

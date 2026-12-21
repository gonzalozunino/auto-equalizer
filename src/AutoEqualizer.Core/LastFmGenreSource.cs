using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core;

/// <summary>
/// Last.fm community tags for the exact song ("thrash metal", "acoustic", "reggaeton"), so two songs by the
/// same artist can get different genres. Returns nothing if the song has no tags, so the app falls back to
/// the artist-level sources. Needs a free API key.
/// </summary>
public sealed class LastFmGenreSource(HttpClient http, Func<string?> apiKey) : IGenreSource
{
    private const int MinCount = 10; // Last.fm counts are 0-100 relative to the top tag; below this is noise.

    public string Name => "Last.fm";

    public async Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct)
    {
        var key = apiKey();
        if (string.IsNullOrWhiteSpace(key)) return [];

        var artist = Uri.EscapeDataString(track.PrimaryArtist);
        var title = Uri.EscapeDataString(CleanTitle(track.Title));
        var tags = await GetTopTagsAsync(
            $"https://ws.audioscrobbler.com/2.0/?method=track.gettoptags&autocorrect=1&format=json&artist={artist}&track={title}&api_key={key}", ct);
        return tags.Where(t => t.Count >= MinCount && !string.IsNullOrWhiteSpace(t.Name))
            .OrderByDescending(t => t.Count)
            .Take(8)
            .Select(t => new GenreTag(t.Name!.ToLowerInvariant(), t.Count / 100.0))
            .ToList();
    }

    /// <summary>Drops Spotify-style suffixes that Last.fm doesn't know: "Song - Remastered 2011" becomes "Song".</summary>
    internal static string CleanTitle(string title)
    {
        var i = title.IndexOf(" - ", StringComparison.Ordinal);
        var t = i > 0 ? title[..i] : title;
        foreach (var marker in new[] { " (feat.", " (with ", " (Remaster", " [Remaster" })
        {
            var j = t.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (j > 0) t = t[..j];
        }
        return t.Trim();
    }

    private async Task<List<LfTag>> GetTopTagsAsync(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        // Unknown songs come back as {"error":6,...} with HTTP 200.
        if (!json.TryGetProperty("toptags", out var top) || !top.TryGetProperty("tag", out var tag)) return [];
        // A single tag is sent as an object instead of a one-item array.
        return tag.ValueKind switch
        {
            JsonValueKind.Array => tag.Deserialize<List<LfTag>>() ?? [],
            JsonValueKind.Object => [tag.Deserialize<LfTag>()!],
            _ => [],
        };
    }

    internal sealed record LfTag(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("count"), JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] int Count);
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core;

/// <summary>
/// Genres from Spotify itself: finds the exact song (from what's playing on your account, or by search),
/// then reads its artists' genres.
/// </summary>
public sealed class SpotifyGenreSource(HttpClient http, Func<CancellationToken, Task<string?>> accessToken) : IGenreSource
{
    public string Name => "Spotify";

    public async Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct)
    {
        var token = await accessToken(ct);
        if (token is null) return []; // Not connected; other sources still work.

        var artistIds = await FromCurrentlyPlayingAsync(track, token, ct) ?? await FromSearchAsync(track, token, ct);
        if (artistIds is null || artistIds.Count == 0) return [];

        var tags = new List<GenreTag>();
        for (var i = 0; i < Math.Min(2, artistIds.Count); i++)
        {
            var artist = await GetAsync<SpArtist>($"https://api.spotify.com/v1/artists/{artistIds[i]}", token, ct);
            // The main artist counts fully; a featured artist only nudges the result.
            var weight = i == 0 ? 1.0 : 0.4;
            tags.AddRange((artist?.Genres ?? []).Select(g => new GenreTag(g, weight)));
        }
        return tags;
    }

    private async Task<List<string>?> FromCurrentlyPlayingAsync(TrackInfo track, string token, CancellationToken ct)
    {
        var playing = await GetAsync<SpPlaying>("https://api.spotify.com/v1/me/player/currently-playing", token, ct);
        var item = playing?.Item;
        if (item?.Name is null || !SameTitle(item.Name, track.Title)) return null;
        return item.Artists?.Select(a => a.Id).OfType<string>().ToList();
    }

    private async Task<List<string>?> FromSearchAsync(TrackInfo track, string token, CancellationToken ct)
    {
        var q = Uri.EscapeDataString($"track:{track.Title} artist:{track.PrimaryArtist}");
        var result = await GetAsync<SpSearch>($"https://api.spotify.com/v1/search?type=track&limit=1&q={q}", token, ct);
        var ids = result?.Tracks?.Items?.FirstOrDefault()?.Artists?.Select(a => a.Id).OfType<string>().ToList();
        if (ids is { Count: > 0 }) return ids;

        var artistQ = Uri.EscapeDataString(track.PrimaryArtist);
        var artists = await GetAsync<SpArtistSearch>($"https://api.spotify.com/v1/search?type=artist&limit=1&q={artistQ}", token, ct);
        return artists?.Artists?.Items?.Select(a => a.Id).OfType<string>().Take(1).ToList();
    }

    internal static bool SameTitle(string a, string b)
    {
        static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var x = Norm(a);
        var y = Norm(b);
        return x.Length > 0 && y.Length > 0 && (x.StartsWith(y) || y.StartsWith(x));
    }

    private async Task<T?> GetAsync<T>(string url, string token, CancellationToken ct) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NoContent) return null; // Nothing playing on the account.
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct);
    }

    private sealed record SpPlaying([property: JsonPropertyName("item")] SpTrack? Item);
    private sealed record SpSearch([property: JsonPropertyName("tracks")] SpPage<SpTrack>? Tracks);
    private sealed record SpArtistSearch([property: JsonPropertyName("artists")] SpPage<SpArtistRef>? Artists);
    private sealed record SpPage<T>([property: JsonPropertyName("items")] List<T>? Items);
    private sealed record SpTrack(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("artists")] List<SpArtistRef>? Artists);
    private sealed record SpArtistRef([property: JsonPropertyName("id")] string? Id);
    private sealed record SpArtist([property: JsonPropertyName("genres")] List<string>? Genres);
}

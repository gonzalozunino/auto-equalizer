using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core;

/// <summary>
/// Apple's free iTunes Search API: finds the exact song and returns its genre ("Metal", "Hip-Hop/Rap", "Latin").
/// No key or account needed. If the exact song isn't in the store, the artist's usual genre is used instead;
/// if the artist isn't there either, nothing is returned and the EQ stays flat.
/// </summary>
public sealed class ITunesGenreSource(HttpClient http) : IGenreSource
{
    public string Name => "iTunes";

    public async Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct)
    {
        var title = CleanTitle(track.Title);
        var term = Uri.EscapeDataString($"{track.PrimaryArtist} {title}");
        var result = await http.GetFromJsonAsync<SearchResult>(
            $"https://itunes.apple.com/search?media=music&entity=song&limit=10&term={term}", ct);

        var songs = result?.Results ?? [];
        var match = songs.FirstOrDefault(r =>
            r.PrimaryGenreName is { Length: > 0 } &&
            SameArtist(r.ArtistName, track.PrimaryArtist) &&
            SameTitle(r.TrackName, title));
        if (match is not null) return [new GenreTag(match.PrimaryGenreName!, 1)];

        // Players credit the composer of classical music and the store credits who plays it.
        var sameTitle = songs.Where(r => title.Length >= 10 && SameTitle(r.TrackName, title)).ToList();
        if (sameTitle.Count >= 2 && sameTitle.All(r => GenreClassifier.Classify(r.PrimaryGenreName ?? "") == Genre.Classical))
            return [new GenreTag(sameTitle[0].PrimaryGenreName!, 0.8)];

        // Song not in the store (e.g. licensing): use the genre most of the artist's songs have.
        var byArtist = songs.Where(r => SameArtist(r.ArtistName, track.PrimaryArtist)).ToList();
        if (byArtist.Count == 0)
        {
            var artistTerm = Uri.EscapeDataString(track.PrimaryArtist);
            var artistResult = await http.GetFromJsonAsync<SearchResult>(
                $"https://itunes.apple.com/search?media=music&entity=song&attribute=artistTerm&limit=25&term={artistTerm}", ct);
            byArtist = (artistResult?.Results ?? []).Where(r => SameArtist(r.ArtistName, track.PrimaryArtist)).ToList();
        }
        var usual = MostCommonGenre(byArtist);
        return usual is null ? [] : [new GenreTag(usual, 0.8)];
    }

    internal static string? MostCommonGenre(IEnumerable<Song> songs) =>
        songs.Where(s => !string.IsNullOrWhiteSpace(s.PrimaryGenreName))
            .GroupBy(s => s.PrimaryGenreName!)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

    /// <summary>Drops suffixes Spotify adds that store titles don't have: "Song - Remastered 2011" becomes "Song".</summary>
    internal static string CleanTitle(string title)
    {
        var i = title.IndexOf(" - ", StringComparison.Ordinal);
        var t = i > 0 ? title[..i] : title;
        foreach (var marker in new[] { " (feat.", " (with ", " (Remaster", " [Remaster", " (Live", " (Radio Edit" })
        {
            var j = t.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (j > 0) t = t[..j];
        }
        return t.Trim();
    }

    private static string Norm(string? s) =>
        new((s ?? "").Normalize(System.Text.NormalizationForm.FormD)
            .Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    internal static bool SameTitle(string? a, string? b)
    {
        string x = Norm(a), y = Norm(b);
        return x.Length > 0 && y.Length > 0 && (x.StartsWith(y) || y.StartsWith(x));
    }

    internal static bool SameArtist(string? a, string? b)
    {
        string x = Norm(a), y = Norm(b);
        return x.Length > 0 && y.Length > 0 && (x.Contains(y) || y.Contains(x));
    }

    internal sealed record SearchResult([property: JsonPropertyName("results")] List<Song>? Results);

    internal sealed record Song(
        [property: JsonPropertyName("artistName")] string? ArtistName,
        [property: JsonPropertyName("trackName")] string? TrackName,
        [property: JsonPropertyName("primaryGenreName")] string? PrimaryGenreName);
}

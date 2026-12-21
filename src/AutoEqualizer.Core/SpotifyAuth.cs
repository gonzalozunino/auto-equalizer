using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core;

/// <summary>Where the Spotify refresh token is kept between runs (the app encrypts it for the Windows user).</summary>
public interface ITokenStore
{
    string? Load();
    void Save(string? refreshToken);
}

/// <summary>
/// Signs in to Spotify with the PKCE flow: no client secret, just the user's own Client ID.
/// The browser sends the login result back to a tiny one-shot listener on 127.0.0.1.
/// </summary>
public sealed class SpotifyAuth(HttpClient http, string clientId, ITokenStore store)
{
    public const int Port = 43821;
    public static string RedirectUri => $"http://127.0.0.1:{Port}/callback";
    public const string Scopes = "user-read-currently-playing user-read-playback-state";

    private string? _accessToken;
    private DateTime _expiresAt;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public string ClientId => clientId;
    public bool IsConnected => !string.IsNullOrEmpty(store.Load());

    /// <summary>Opens the Spotify login page and waits (up to 3 minutes) for the user to approve.</summary>
    public async Task ConnectAsync(Action<string> openBrowser, CancellationToken ct)
    {
        var verifier = CreateVerifier();
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var url = "https://accounts.spotify.com/authorize" +
                  $"?client_id={Uri.EscapeDataString(clientId)}" +
                  "&response_type=code" +
                  $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
                  "&code_challenge_method=S256" +
                  $"&code_challenge={CreateChallenge(verifier)}" +
                  $"&scope={Uri.EscapeDataString(Scopes)}" +
                  $"&state={state}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var listener = new TcpListener(IPAddress.Loopback, Port);
        listener.Start();
        try
        {
            openBrowser(url);
            var query = await WaitForCallbackAsync(listener, timeout.Token);
            if (query.GetValueOrDefault("state") != state) throw new InvalidOperationException("Spotify login didn't match. Try again.");
            if (query.TryGetValue("error", out var error)) throw new InvalidOperationException($"Spotify said: {error}");
            if (!query.TryGetValue("code", out var code)) throw new InvalidOperationException("Spotify didn't return a login code.");

            await RequestTokenAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["client_id"] = clientId,
                ["code_verifier"] = verifier,
            }, timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }

    public void Disconnect()
    {
        _accessToken = null;
        store.Save(null);
    }

    /// <summary>A valid access token, refreshed when needed, or null if the user hasn't connected.</summary>
    public async Task<string?> GetAccessTokenAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_accessToken is not null && DateTime.UtcNow < _expiresAt) return _accessToken;
            var refresh = store.Load();
            if (string.IsNullOrEmpty(refresh)) return null;
            await RequestTokenAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refresh,
                ["client_id"] = clientId,
            }, ct);
            return _accessToken;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task RequestTokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await http.PostAsync("https://accounts.spotify.com/api/token", new FormUrlEncodedContent(form), ct);
        if (response.StatusCode == HttpStatusCode.BadRequest && form["grant_type"] == "refresh_token")
        {
            // The user revoked access or the token expired for good: they need to connect again.
            store.Save(null);
            _accessToken = null;
            return;
        }
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(ct)
                    ?? throw new InvalidOperationException("Empty token response from Spotify.");
        _accessToken = token.AccessToken;
        _expiresAt = DateTime.UtcNow.AddSeconds(Math.Max(60, token.ExpiresIn - 60));
        if (!string.IsNullOrEmpty(token.RefreshToken)) store.Save(token.RefreshToken);
    }

    private static async Task<Dictionary<string, string>> WaitForCallbackAsync(TcpListener listener, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            await using var stream = client.GetStream();
            var buffer = new byte[8192];
            var read = await stream.ReadAsync(buffer, ct);
            var requestLine = Encoding.ASCII.GetString(buffer, 0, read).Split("\r\n")[0];
            var parts = requestLine.Split(' ');
            var target = parts.Length > 1 ? parts[1] : "";

            if (!target.StartsWith("/callback", StringComparison.Ordinal))
            {
                await WriteResponseAsync(stream, "404 Not Found", "", ct); // e.g. the browser asking for a favicon
                continue;
            }

            var query = ParseQuery(target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "");
            var ok = query.ContainsKey("code");
            await WriteResponseAsync(stream, "200 OK", ok
                ? "<h2>AutoEqualizer is connected to Spotify.</h2><p>You can close this tab.</p>"
                : "<h2>Spotify login was cancelled.</h2><p>You can close this tab and try again.</p>", ct);
            return query;
        }
    }

    private static async Task WriteResponseAsync(NetworkStream stream, string status, string body, CancellationToken ct)
    {
        var html = $"<!doctype html><html><body style=\"font-family:Segoe UI,sans-serif;background:#1c1c24;color:#fff;padding:40px\">{body}</body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        var header = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), ct);
        await stream.WriteAsync(bytes, ct);
    }

    internal static Dictionary<string, string> ParseQuery(string query) =>
        query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .GroupBy(kv => Uri.UnescapeDataString(kv[0]))
            .ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First().ElementAtOrDefault(1) ?? "").Replace('+', ' '));

    internal static string CreateVerifier() => Base64Url(RandomNumberGenerator.GetBytes(48));

    internal static string CreateChallenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken);
}

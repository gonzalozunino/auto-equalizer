using System.Net;
using System.Text;
using AutoEqualizer.Core;
using Xunit;

public class SpotifyAuthTests
{
    private sealed class MemoryStore : ITokenStore
    {
        public string? Token;
        public string? Load() => Token;
        public void Save(string? refreshToken) => Token = refreshToken;
    }

    private sealed class TokenHandler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public void ChallengeMatchesRfc7636Example() =>
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            SpotifyAuth.CreateChallenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));

    [Fact]
    public async Task FullLoginThroughLoopbackListener()
    {
        var store = new MemoryStore();
        var tokens = new TokenHandler("""{"access_token":"acc","expires_in":3600,"refresh_token":"ref"}""");
        var auth = new SpotifyAuth(new HttpClient(tokens), "my-client", store);

        // Stand in for the browser: read state from the login URL and hit the callback like Spotify would.
        await auth.ConnectAsync(url =>
        {
            var state = SpotifyAuth.ParseQuery(new Uri(url).Query.TrimStart('?'))["state"];
            _ = Task.Run(async () =>
            {
                using var browser = new HttpClient();
                await browser.GetStringAsync($"{SpotifyAuth.RedirectUri}?code=abc123&state={state}");
            });
        }, CancellationToken.None);

        Assert.Equal("ref", store.Token);
        Assert.True(auth.IsConnected);
        Assert.Contains("code=abc123", tokens.Bodies[0]);
        Assert.Contains("code_verifier=", tokens.Bodies[0]);
        Assert.Equal("acc", await auth.GetAccessTokenAsync(default));
    }

    [Fact]
    public async Task RefreshesFromStoredToken()
    {
        var store = new MemoryStore { Token = "old" };
        var tokens = new TokenHandler("""{"access_token":"fresh","expires_in":3600}""");
        var auth = new SpotifyAuth(new HttpClient(tokens), "c", store);

        Assert.Equal("fresh", await auth.GetAccessTokenAsync(default));
        Assert.Contains("grant_type=refresh_token", tokens.Bodies[0]);
        Assert.Equal("old", store.Token); // Spotify didn't send a new one, keep the old.
    }

    [Fact]
    public async Task RevokedRefreshTokenDisconnects()
    {
        var store = new MemoryStore { Token = "revoked" };
        var auth = new SpotifyAuth(new HttpClient(new TokenHandler("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest)), "c", store);

        Assert.Null(await auth.GetAccessTokenAsync(default));
        Assert.False(auth.IsConnected);
    }
}

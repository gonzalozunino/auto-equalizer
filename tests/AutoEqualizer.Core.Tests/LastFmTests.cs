using AutoEqualizer.Core;
using Xunit;

public class LastFmTests
{
    private static LastFmGenreSource Source(Func<Uri, string> respond, string? key = "k") =>
        new(new HttpClient(new SourceTests.FakeHandler(respond)), () => key);

    [Fact]
    public async Task ReadsSongTagsAndDropsNoise()
    {
        var lastfm = Source(_ => """{"toptags":{"tag":[{"count":100,"name":"Acoustic"},{"count":"80","name":"folk"},{"count":5,"name":"seen live"}]}}""");
        var tags = await lastfm.GetTagsAsync(new TrackInfo("Song - Remastered", "Band"), default);
        Assert.Equal(["acoustic", "folk"], tags.Select(t => t.Name));
        Assert.Equal(0.8, tags[1].Weight);
    }

    [Fact]
    public async Task UnknownSongGivesNothing()
    {
        var lastfm = Source(_ => """{"error":6,"message":"Track not found"}""");
        Assert.Empty(await lastfm.GetTagsAsync(new TrackInfo("Unknown", "Nobody"), default));
    }

    [Fact]
    public async Task SingleTagObjectIsHandled()
    {
        var lastfm = Source(_ => """{"toptags":{"tag":{"count":100,"name":"jazz"}}}""");
        Assert.Equal("jazz", Assert.Single(await lastfm.GetTagsAsync(new TrackInfo("x", "y"), default)).Name);
    }

    [Fact]
    public async Task NoKeyMeansNoCalls()
    {
        var lastfm = Source(_ => throw new InvalidOperationException(), key: null);
        Assert.Empty(await lastfm.GetTagsAsync(new TrackInfo("x", "y"), default));
    }

    [Theory]
    [InlineData("Paint It, Black - Remastered 2009", "Paint It, Black")]
    [InlineData("Señorita (feat. Someone)", "Señorita")]
    [InlineData("Song (Remastered 2011)", "Song")]
    [InlineData("HUMBLE.", "HUMBLE.")]
    public void CleansTitles(string raw, string clean) => Assert.Equal(clean, LastFmGenreSource.CleanTitle(raw));
}

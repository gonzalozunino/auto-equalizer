using AutoEqualizer.Core;
using Xunit;

public class ITunesTests
{
    private static ITunesGenreSource Source(string json) =>
        new(new HttpClient(new SourceTests.FakeHandler(_ => json)));

    [Fact]
    public async Task PicksTheMatchingSongsGenre()
    {
        var source = Source("""
            {"resultCount":3,"results":[
              {"artistName":"Some Cover Band","trackName":"Enter Sandman","primaryGenreName":"Pop"},
              {"artistName":"Metallica","trackName":"Nothing Else Matters","primaryGenreName":"Rock"},
              {"artistName":"Metallica","trackName":"Enter Sandman (Remastered)","primaryGenreName":"Metal"}]}
            """);

        var tags = await source.GetTagsAsync(new TrackInfo("Enter Sandman - Remastered 2021", "Metallica"), default);

        Assert.Equal("Metal", Assert.Single(tags).Name);
        Assert.Equal(Genre.Metal, GenreClassifier.Classify(tags));
    }

    [Fact]
    public async Task SongMissingUsesTheArtistsUsualGenre()
    {
        var source = Source("""
            {"results":[
              {"artistName":"Rockabye Baby!","trackName":"Tití Me Preguntó","primaryGenreName":"Children's Music"},
              {"artistName":"Bad Bunny","trackName":"MÍA (feat. Drake)","primaryGenreName":"Urbano latino"},
              {"artistName":"J Balvin & Bad Bunny","trackName":"LA CANCIÓN","primaryGenreName":"Urbano latino"}]}
            """);

        var tags = await source.GetTagsAsync(new TrackInfo("Tití Me Preguntó", "Bad Bunny"), default);

        Assert.Equal(Genre.Latin, GenreClassifier.Classify(tags));
    }

    [Fact]
    public async Task UnknownArtistGivesNothing()
    {
        var source = Source("""{"resultCount":1,"results":[{"artistName":"Other","trackName":"Other","primaryGenreName":"Rock"}]}""");
        Assert.Empty(await source.GetTagsAsync(new TrackInfo("Mystery", "Nobody"), default));
    }

    [Theory]
    [InlineData("Hip-Hop/Rap", Genre.HipHop)]
    [InlineData("R&B/Soul", Genre.RnB)]
    [InlineData("Singer/Songwriter", Genre.Acoustic)]
    [InlineData("Alternative", Genre.Rock)]
    [InlineData("Dance", Genre.Electronic)]
    [InlineData("Pop Latino", Genre.Latin)]
    [InlineData("Urbano latino", Genre.Latin)]
    [InlineData("Música Mexicana", Genre.Latin)]
    [InlineData("Soundtrack", Genre.Classical)]
    [InlineData("Hard Rock", Genre.Rock)]
    public void ITunesGenreNames(string name, Genre expected) => Assert.Equal(expected, GenreClassifier.Classify(name));

    [Theory]
    [InlineData("Paint It, Black - Remastered 2009", "Paint It, Black")]
    [InlineData("Señorita (feat. Someone)", "Señorita")]
    [InlineData("HUMBLE.", "HUMBLE.")]
    public void CleansTitles(string raw, string clean) => Assert.Equal(clean, ITunesGenreSource.CleanTitle(raw));

    [Fact]
    public async Task Finds_classical_music_credited_to_its_composer()
    {
        const string results = """
            {"resultCount":2,"results":[
              {"artistName":"Yo-Yo Ma","trackName":"Cello Suite No. 1 in G Major","primaryGenreName":"Classical"},
              {"artistName":"Mischa Maisky","trackName":"Cello Suite No. 1 in G Major","primaryGenreName":"%"}]}
            """;
        var track = new TrackInfo("Cello Suite No. 1 in G Major", "Johann Sebastian Bach", "");
        var tags = await Source(results.Replace("%", "Classical")).GetTagsAsync(track, default);
        Assert.Equal(Genre.Classical, GenreClassifier.Classify(Assert.Single(tags).Name));
        Assert.Empty(await Source(results.Replace("%", "Rock")).GetTagsAsync(track, default));
    }

    [Fact]
    public async Task A_cover_of_a_classical_piece_has_the_artists_genre()
    {
        var source = new ITunesGenreSource(new HttpClient(new SourceTests.FakeHandler(url => url.ToString()!.Contains("artistTerm")
            ? """{"results":[{"artistName":"The Night Trams","trackName":"Paper Lanterns","primaryGenreName":"Rock"}]}"""
            : """
              {"results":[{"artistName":"Harbor Orchestra","trackName":"Canon in D Major","primaryGenreName":"Classical"},
                {"artistName":"Velvet Quartet","trackName":"Canon in D Major","primaryGenreName":"Classical"}]}
              """)));
        var tags = await source.GetTagsAsync(new TrackInfo("Canon in D Major", "The Night Trams"), default);
        Assert.Equal("Rock", Assert.Single(tags).Name);
    }

    [Fact]
    public void Tropical_music_is_latin() => Assert.Equal(Genre.Latin, GenreClassifier.Classify("Música tropical"));

    [Fact]
    public void MatchesAccentsAndCase() => Assert.True(ITunesGenreSource.SameArtist("Beyoncé", "beyonce"));
}

using System.Net;
using System.Text;
using AutoEqualizer.Core;
using Xunit;

public class GenreClassifierTests
{
    [Theory]
    [InlineData("thrash metal", Genre.Metal)]
    [InlineData("heavy metal", Genre.Metal)]
    [InlineData("classic rock", Genre.Rock)]
    [InlineData("pop rock", Genre.Rock)]
    [InlineData("rock nacional", Genre.Rock)]
    [InlineData("Rap/Hip Hop", Genre.HipHop)]
    [InlineData("reggaeton", Genre.Latin)]
    [InlineData("latin pop", Genre.Latin)]
    [InlineData("Latin Music", Genre.Latin)]
    [InlineData("Soul & Funk", Genre.RnB)]
    [InlineData("R&B", Genre.RnB)]
    [InlineData("bebop", Genre.Jazz)]
    [InlineData("Classical", Genre.Classical)]
    [InlineData("Films/Games", Genre.Classical)]
    [InlineData("dance-pop", Genre.Pop)]
    [InlineData("synthpop", Genre.Pop)]
    [InlineData("Dance", Genre.Electronic)]
    [InlineData("deep house", Genre.Electronic)]
    [InlineData("indie folk", Genre.Acoustic)]
    [InlineData("Country", Genre.Acoustic)]
    public void ClassifiesLabels(string label, Genre expected) =>
        Assert.Equal(expected, GenreClassifier.Classify(label));

    [Theory]
    [InlineData("seen live")]
    [InlineData("british")]
    [InlineData("")]
    public void IgnoresNonGenreTags(string label) => Assert.Null(GenreClassifier.Classify(label));

    [Fact]
    public void MetallicaIsMetalEvenWhenDeezerSaysRock()
    {
        var tags = new[]
        {
            new GenreTag("Rock", 1),            // Deezer album genre
            new GenreTag("thrash metal", 1),    // MusicBrainz, most voted
            new GenreTag("heavy metal", 0.8),
            new GenreTag("hard rock", 0.3),
            new GenreTag("american", 0.2),
        };
        Assert.Equal(Genre.Metal, GenreClassifier.Classify(tags));
    }

    [Fact]
    public void RollingStonesIsRock()
    {
        var tags = new[]
        {
            new GenreTag("Rock", 1), new GenreTag("rock", 1), new GenreTag("blues rock", 0.6),
            new GenreTag("rhythm and blues", 0.2), new GenreTag("british", 0.5),
        };
        Assert.Equal(Genre.Rock, GenreClassifier.Classify(tags));
    }

    [Fact]
    public void TieGoesToTheMoreDistinctiveGenre() =>
        Assert.Equal(Genre.HipHop, GenreClassifier.Classify([new GenreTag("Pop"), new GenreTag("hip hop")]));

    [Fact]
    public void NothingRecognisedGivesNull() =>
        Assert.Null(GenreClassifier.Classify([new GenreTag("seen live")]));
}

public class TrackInfoTests
{
    [Theory]
    [InlineData("Daft Punk, Pharrell Williams", "Daft Punk")]
    [InlineData("Simon & Garfunkel", "Simon & Garfunkel")]
    [InlineData("Bad Bunny feat. Drake", "Bad Bunny")]
    public void PrimaryArtist(string artist, string expected) =>
        Assert.Equal(expected, new TrackInfo("x", artist).PrimaryArtist);
}

public class SourceTests
{
    private sealed class FakeHandler(Func<Uri, string> respond) : HttpMessageHandler
    {
        public List<Uri> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(respond(request.RequestUri!), Encoding.UTF8, "application/json"),
            });
        }
    }

    [Fact]
    public async Task DeezerReadsAlbumGenres()
    {
        var handler = new FakeHandler(uri => uri.AbsolutePath switch
        {
            "/search" => """{"data":[{"id":3135556,"title":"Enter Sandman","album":{"id":302127,"title":"Metallica"}}],"total":1}""",
            "/album/302127" => """{"id":302127,"genre_id":152,"genres":{"data":[{"id":152,"name":"Rock","type":"genre"},{"id":464,"name":"Metal","type":"genre"}]}}""",
            _ => "{}",
        });
        var source = new DeezerGenreSource(new HttpClient(handler));

        var tags = await source.GetTagsAsync(new TrackInfo("Enter Sandman", "Metallica"), default);

        Assert.Equal(["Rock", "Metal"], tags.Select(t => t.Name));
    }

    [Fact]
    public async Task DeezerFallsBackToArtistSearch()
    {
        var handler = new FakeHandler(uri =>
            uri.AbsolutePath == "/search" && uri.Query.Contains("track")
                ? """{"data":[],"total":0}"""
                : uri.AbsolutePath == "/search"
                    ? """{"data":[{"album":{"id":7}}]}"""
                    : """{"genres":{"data":[{"name":"Jazz"}]}}""");
        var source = new DeezerGenreSource(new HttpClient(handler));

        var tags = await source.GetTagsAsync(new TrackInfo("So What - Remastered 2009", "Miles Davis"), default);

        Assert.Equal("Jazz", Assert.Single(tags).Name);
        Assert.Equal(3, handler.Calls.Count);
    }

    [Fact]
    public async Task MusicBrainzWeightsTagsByVotes()
    {
        var handler = new FakeHandler(_ =>
            """{"artists":[{"id":"65f4f0c5","score":100,"name":"Metallica","tags":[{"count":20,"name":"thrash metal"},{"count":10,"name":"heavy metal"},{"count":2,"name":"rock"}]}]}""");
        var source = new MusicBrainzGenreSource(new HttpClient(handler));

        var tags = await source.GetTagsAsync(new TrackInfo("One", "Metallica"), default);

        Assert.Equal("thrash metal", tags[0].Name);
        Assert.Equal(1.0, tags[0].Weight);
        Assert.Equal(0.5, tags[1].Weight);
    }

    [Fact]
    public async Task MusicBrainzIgnoresWeakMatches()
    {
        var handler = new FakeHandler(_ => """{"artists":[{"id":"x","score":40,"name":"Someone Else","tags":[{"count":5,"name":"rock"}]}]}""");
        var source = new MusicBrainzGenreSource(new HttpClient(handler));

        Assert.Empty(await source.GetTagsAsync(new TrackInfo("Song", "Unknown Band"), default));
    }
}

public class ResolverTests
{
    private sealed class StubSource(string name, Func<TrackInfo, IReadOnlyList<GenreTag>> tags) : IGenreSource
    {
        public int Calls;
        public string Name => name;

        public Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(tags(track));
        }
    }

    private sealed class FailingSource : IGenreSource
    {
        public string Name => "Broken";
        public Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct) =>
            throw new HttpRequestException("offline");
    }

    [Fact]
    public async Task CombinesSourcesAndSurvivesFailures()
    {
        var failures = new List<string>();
        var resolver = new GenreResolver([new FailingSource(), new StubSource("A", _ => [new GenreTag("reggaeton")])]);
        resolver.SourceFailed += (name, _) => failures.Add(name);

        var result = await resolver.ResolveAsync(new TrackInfo("Tití Me Preguntó", "Bad Bunny"));

        Assert.Equal(Genre.Latin, result.Genre);
        Assert.Equal(["Broken"], failures);
    }

    [Fact]
    public async Task CachesAnswersOnDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ae-cache-{Guid.NewGuid()}.json");
        try
        {
            var source = new StubSource("A", _ => [new GenreTag("jazz")]);
            var track = new TrackInfo("Take Five", "The Dave Brubeck Quartet");

            await new GenreResolver([source], path).ResolveAsync(track);
            var second = await new GenreResolver([source], path).ResolveAsync(track);

            Assert.Equal(1, source.Calls);
            Assert.True(second.FromCache);
            Assert.Equal(Genre.Jazz, second.Genre);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task DoesNotCacheUnknowns()
    {
        var source = new StubSource("A", _ => []);
        var resolver = new GenreResolver([source]);
        var track = new TrackInfo("Mystery", "Nobody");

        Assert.Null((await resolver.ResolveAsync(track)).Genre);
        await resolver.ResolveAsync(track);

        Assert.Equal(2, source.Calls);
    }
}

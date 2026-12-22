using AutoEqualizer.Core;
using Xunit;

public sealed class GenreEditTests : IDisposable
{
    private static readonly TrackInfo Angie = new("Angie", "The Rolling Stones");
    private static readonly TrackInfo PaintIt = new("Paint It, Black", "The Rolling Stones, Someone Else");
    private static readonly TrackInfo SoWhat = new("So What", "Miles Davis");
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ae-edit-{Guid.NewGuid()}.json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void SongChoiceOnlyAppliesToThatSongAndSurvivesRestart()
    {
        new GenreChoices(_path).Set(Angie, Genre.Acoustic, ChoiceScope.Song);
        var loaded = new GenreChoices(_path);
        Assert.Equal(new GenreChoice(Genre.Acoustic, ChoiceScope.Song), loaded.For(Angie));
        Assert.Null(loaded.For(PaintIt));
    }

    [Fact]
    public void ArtistChoiceAppliesToAllTheirSongsButSongChoiceWins()
    {
        var c = new GenreChoices(_path);
        c.Set(Angie, Genre.Metal, ChoiceScope.Artist);
        c.Set(PaintIt, Genre.Pop, ChoiceScope.Song);
        Assert.Equal(Genre.Metal, c.For(Angie)?.Genre);
        Assert.Equal(Genre.Pop, c.For(PaintIt)?.Genre);
        Assert.Null(c.For(SoWhat));
    }

    [Fact]
    public void ChoosingForTheArtistReplacesTheSongsOwnChoice()
    {
        var c = new GenreChoices();
        c.Set(Angie, Genre.Pop, ChoiceScope.Song);
        c.Set(Angie, Genre.Metal, ChoiceScope.Artist);
        Assert.Equal(new GenreChoice(Genre.Metal, ChoiceScope.Artist), c.For(Angie));
    }

    [Fact]
    public void WithoutAnArtistTheChoiceIsKeptForTheSong()
    {
        var c = new GenreChoices();
        c.Set(new TrackInfo("Demo 1", ""), Genre.Rock, ChoiceScope.Artist);
        Assert.Equal(Genre.Rock, c.For(new TrackInfo("Demo 1", ""))?.Genre);
        Assert.Null(c.For(new TrackInfo("Demo 2", "")));
    }

    [Fact]
    public void ForgetAndSnapshotRestore()
    {
        var c = new GenreChoices(_path);
        c.Set(Angie, Genre.Metal, ChoiceScope.Artist);
        var undo = c.Snapshot();
        c.Forget(Angie, ChoiceScope.Artist);
        Assert.Null(new GenreChoices(_path).For(Angie));
        undo();
        Assert.Equal(Genre.Metal, new GenreChoices(_path).For(Angie)?.Genre);
    }

    [Fact]
    public void ForgettingTheSongKeepsTheArtistAndTheOtherWayAround()
    {
        var c = new GenreChoices(_path);
        c.Set(Angie, Genre.Metal, ChoiceScope.Artist);
        c.Set(Angie, Genre.Pop, ChoiceScope.Song);
        c.Forget(Angie, ChoiceScope.Song);
        Assert.Equal(new GenreChoice(Genre.Metal, ChoiceScope.Artist), new GenreChoices(_path).For(Angie));

        c.Set(Angie, Genre.Pop, ChoiceScope.Song);
        c.Forget(Angie, ChoiceScope.Artist);
        Assert.Equal(new GenreChoice(Genre.Pop, ChoiceScope.Song), new GenreChoices(_path).For(Angie));
        Assert.Null(c.For(PaintIt));
    }

    [Fact]
    public void WhenSavingFailsNothingChanges()
    {
        // The folder is really a file, so writing inside it always fails.
        File.WriteAllText(_path, "");
        var blocked = Path.Combine(_path, "x.json");

        var presets = new GenrePresets(blocked);
        Assert.ThrowsAny<IOException>(() => presets.Set(Genre.Rock, new double[EqBands.Count]));
        Assert.False(presets.IsEdited(Genre.Rock));
        Assert.Equal(DefaultPresets.For(Genre.Rock).Gains, presets.GainsFor(Genre.Rock));

        var choices = new GenreChoices(blocked);
        Assert.ThrowsAny<IOException>(() => choices.Set(Angie, Genre.Pop, ChoiceScope.Song));
        Assert.Null(choices.For(Angie));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"Songs":{"angie":"Polka"},"Artists":null}""")]
    public void BadChoicesFileIsIgnored(string content)
    {
        File.WriteAllText(_path, content);
        Assert.Null(new GenreChoices(_path).For(Angie));
    }

    [Fact]
    public void EditedGenreIsSavedAndOthersKeepTheirSound()
    {
        var gains = DefaultPresets.For(Genre.Rock).Gains.ToArray();
        gains[0] = 40;
        new GenrePresets(_path).Set(Genre.Rock, gains);
        var loaded = new GenrePresets(_path);
        Assert.True(loaded.IsEdited(Genre.Rock));
        Assert.Equal(EqPreset.MaxGain, loaded.GainsFor(Genre.Rock)[0]);
        Assert.False(loaded.IsEdited(Genre.Jazz));
        Assert.Equal(DefaultPresets.For(Genre.Jazz).Gains, loaded.GainsFor(Genre.Jazz));
    }

    [Fact]
    public void SavingTheOriginalSoundRemovesTheEdit()
    {
        var p = new GenrePresets(_path);
        p.Set(Genre.Rock, new double[10]);
        p.Set(Genre.Rock, DefaultPresets.For(Genre.Rock).Gains);
        Assert.False(p.IsEdited(Genre.Rock));
        Assert.False(new GenrePresets(_path).IsEdited(Genre.Rock));
    }

    [Fact]
    public void UnknownOrMalformedGenresAreSkipped()
    {
        File.WriteAllText(_path, """{"Polka":[1,1,1,1,1,1,1,1,1,1],"Jazz":[1],"Pop":null,"Rock":[1,1,1,1,1,1,1,1,1,1]}""");
        var p = new GenrePresets(_path);
        Assert.True(p.IsEdited(Genre.Rock));
        Assert.False(p.IsEdited(Genre.Jazz));
        Assert.False(p.IsEdited(Genre.Pop));
    }

    // ---- Cover ----

    private static byte[] Picture(int w, int h, Func<int, int, bool> opaque)
    {
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (opaque(x, y)) px[(y * w + x) * 4 + 3] = 255;
        return px;
    }

    [Fact]
    public void CropsTransparentEdgesAndTheLogoBelow() =>
        Assert.Equal((33, 0, 234), CoverCrop.Find(Picture(300, 300, (x, y) => x is >= 33 and < 267 && y < 234 || y is > 250 and < 290 && x is > 100 and < 200), 300, 300));

    [Fact]
    public void FullPictureIsShownWhole() => Assert.Equal((0, 0, 300), CoverCrop.Find(Picture(300, 300, (_, _) => true), 300, 300));

    [Fact]
    public void WidePictureIsCentred() => Assert.Equal((80, 0, 90), CoverCrop.Find(Picture(250, 90, (_, _) => true), 250, 90));

    [Fact]
    public void FullyTransparentPictureDoesNotCrash() => Assert.Equal((0, 0, 50), CoverCrop.Find(Picture(50, 50, (_, _) => false), 50, 50));
}

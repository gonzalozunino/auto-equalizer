using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using Xunit;

namespace AutoEqualizer.Core.Tests.Listening;

public sealed class SongMemoryTests : IDisposable
{
    private static readonly SongReading Reading = new([5.5, 5, 3, 0.8, -0.2, -1.2, -3.6, -3.4, 0.4, 1.4], [5.3, 3.4, 0.3, -1, -3.5, 0.9], 8.4, null, 61);
    private readonly string _folder = Directory.CreateTempSubdirectory("ae-memory-").FullName;
    private string File => Path.Combine(_folder, "song-memory.json");

    public void Dispose() => Directory.Delete(_folder, true);

    private static TrackInfo Song(string title, string album = "") => new(title, "The Night Trams", album);

    [Fact]
    public void Remembers_after_closing_and_forgets_all()
    {
        var memory = new SongMemory(File);
        memory.Set(Song("Paper Lanterns", "Studio"), new RememberedSong(Reading));
        memory.Set(Song("Paper Lanterns", "Studio"), new RememberedSong(Reading, EaseChoice.Ease, Genre.Rock));
        memory.Set(Song("Other"), new RememberedSong(Reading with { Contrast = 4.24 }));
        memory = new SongMemory(File);
        Assert.Equal(2, memory.Count);
        var song = memory.For(Song("Paper Lanterns", "studio"))!;
        Assert.Equal((EaseChoice.Ease, Genre.Rock), (song.Choice!.Value, song.Genre!.Value));
        Assert.Equal(Reading.Zones, song.Reading.Zones);
        Assert.Equal(Reading.Bands, song.Reading.Bands);
        Assert.Equal(61, song.Reading.Seconds);
        Assert.Null(song.Reading.Contrast);
        Assert.Equal(4.2, memory.For(Song("Other"))!.Reading.Contrast);
        Assert.Null(memory.For(Song("Paper Lanterns", "Live")));

        memory.Clear();
        Assert.False(System.IO.File.Exists(File));
        Assert.Equal(0, memory.Count);
        memory.Clear(); // Nothing left to delete.
    }

    [Fact]
    public void Remembers_the_detail_and_a_change_for_each_preset()
    {
        var fix = new SongFix("Rock", new(SongTopic.Boomy, [new(FilterType.Peak, 90, -3, 1.4), new(FilterType.Peak, 220, -1, 1)]),
            new(SongTopic.Harsh, [new(FilterType.Peak, 3400, -2.5, 1.4)]));
        var other = new SongFix("custom:Loud", new(SongTopic.Muddy, [new(FilterType.Peak, 300, -2, 1.4)]));
        double[] detail = [.. SongReading.DetailHz.Select((_, i) => i / 10.0)];
        new SongMemory(File).Set(Song("Paper Lanterns"), new RememberedSong(Reading with { Detail = detail }) { Fixes = [fix, other] });
        var song = new SongMemory(File).For(Song("Paper Lanterns"))!;
        Assert.Equal(detail, song.Reading.Detail);
        Assert.Equal(2, song.Fixes.Count);
        Assert.True(fix.SameAs(song.Fixes[0]));
        Assert.True(other.SameAs(song.Fixes[1]));
        Assert.Null(song.Choice);
    }

    [Fact]
    public void Lists_the_latest_songs_with_their_names()
    {
        var memory = new SongMemory(File);
        memory.Set(Song("First"), new RememberedSong(Reading) { Name = new SongName("First", "The Night Trams", Genre.Rock) });
        memory.Set(Song("Second"), new RememberedSong(Reading));
        memory = new SongMemory(File);
        Assert.Equal([SongMemory.Key(Song("Second")), SongMemory.Key(Song("First"))], memory.Latest.Select(s => s.Key));
        Assert.Equal([null, new SongName("First", "The Night Trams", Genre.Rock)], memory.Latest.Select(s => s.Song.Name));
    }

    [Theory]
    [InlineData("""{"Preset":"Rock","Low":{"Topic":"Boomy","Filters":[[90,3,1.4]]}}""")] // Raises.
    [InlineData("""{"Preset":"Rock","Low":{"Topic":"Boomy","Filters":[[90,-20,1.4]]}}""")]
    [InlineData("""{"Preset":"Rock","Low":{"Topic":"Boomy","Filters":[[90,-3]]}}""")]
    [InlineData("""{"Preset":"Rock","Low":{"Topic":"Boomy","Filters":[null]}}""")]
    [InlineData("""{"Preset":"Rock","Low":{"Topic":"Boomy","Filters":[]}}""")]
    [InlineData("""{"Preset":"Rock","Low":{"Topic":"Harsh","Filters":[[90,-3,1.4]]}}""")]
    [InlineData("""{"Preset":null,"Low":{"Topic":"Boomy","Filters":[[90,-3,1.4]]}}""")]
    [InlineData("""{"Preset":"Rock"}""")]
    public void Ignores_a_change_it_couldnt_have_made(string fix)
    {
        System.IO.File.WriteAllText(File, $$"""[{"Song":"a|the night trams|","Bands":[1,0,0,0,0,0,0,0,0,0],"Zones":[0,0,0,0,0,0],"Seconds":70,"Fixes":[{{fix}},null],"Detail":[1]}]""");
        var memory = new SongMemory(File);
        Assert.Equal(1, memory.Count);
        Assert.Contains("\"Fixes\"", System.IO.File.ReadAllText(File));
        memory.Set(Song("b"), new RememberedSong(Reading));
        Assert.Contains("\"Fixes\":null", System.IO.File.ReadAllText(File));
        Assert.DoesNotContain("Filters", System.IO.File.ReadAllText(File));
    }

    [Fact]
    public void Ignores_what_it_cant_use()
    {
        System.IO.File.WriteAllText(File, """
            [null, {"Song":"a","Bands":[1],"Zones":[1],"Seconds":70},
             {"Song":"b","Bands":[1,0,0,0,0,0,0,0,0,0],"Zones":[0,0,0,0,0,0],"Seconds":70},
             {"Song":"b","Bands":[0,0,0,0,0,0,0,0,0,0],"Zones":[0,0,0,0,0,0],"Seconds":70,"Choice":"Explode","Genre":"Rock"}]
            """);
        Assert.Equal(1, new SongMemory(File).Count);
        System.IO.File.WriteAllText(File, "{ broken");
        Assert.Equal(0, new SongMemory(File).Count);
    }

    [Fact]
    public void Answers_stay_longer_than_songs_without_one()
    {
        var memory = new SongMemory();
        memory.Set(Song("Answered"), new RememberedSong(Reading, EaseChoice.Keep, Genre.Rock));
        memory.Set(Song("Changed"), new RememberedSong(Reading) { Fixes = [new SongFix("Rock", new(SongTopic.Boomy, [new(FilterType.Peak, 90, -3, 1.4)]))] });
        for (var i = 0; i <= SongMemory.Limit; i++) memory.Set(Song($"Song {i}"), new RememberedSong(Reading));
        Assert.Equal(SongMemory.Limit, memory.Count);
        Assert.NotNull(memory.For(Song("Answered")));
        Assert.NotNull(memory.For(Song("Changed")));
        Assert.Null(memory.For(Song("Song 1")));

        memory = new SongMemory();
        for (var i = 0; i < SongMemory.Limit; i++) memory.Set(Song($"Song {i}"), new RememberedSong(Reading, EaseChoice.Ease, Genre.Rock));
        memory.Set(Song("New"), new RememberedSong(Reading));
        Assert.NotNull(memory.For(Song("New")));
        Assert.Null(memory.For(Song("Song 0")));
    }

    [Fact]
    public void Has_nothing_to_forget_without_its_folder() => new SongMemory(Path.Combine(_folder, "missing", "songs.json")).Clear();

    [Fact]
    public void Makes_room_for_new_songs()
    {
        var memory = new SongMemory();
        for (var i = 0; i <= SongMemory.Limit; i++) memory.Set(Song($"Song {i}"), new RememberedSong(Reading));
        Assert.Equal(SongMemory.Limit, memory.Count);
        Assert.Null(memory.For(Song("Song 0")));
        Assert.NotNull(memory.For(Song($"Song {SongMemory.Limit}")));
    }
}

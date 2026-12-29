using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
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
        for (var i = 0; i <= SongMemory.Limit; i++) memory.Set(Song($"Song {i}"), new RememberedSong(Reading));
        Assert.Equal(SongMemory.Limit, memory.Count);
        Assert.NotNull(memory.For(Song("Answered")));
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

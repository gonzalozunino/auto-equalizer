using AutoEqualizer.Listening;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>The engine that plays the two sides of every comparison, without a window or a real player.</summary>
[Collection(WpfCollection.Name)]
public class ComparisonPlayerTests(WpfThread wpf)
{
    private sealed class Passage : IPassage
    {
        public int Restarts, Rounds;
        public bool Works = true, Disposed;
        public bool Failed { get; set; }
        public TimeSpan Delay => TimeSpan.FromMilliseconds(200);
        public bool Restart()
        {
            if (Works) Restarts++;
            return Works;
        }
        public void Next() => Rounds++;
        public void Dispose() => Disposed = true;
    }

    private TimeSpan _now;
    private string? _music = "one";
    private bool _active, _elsewhere, _canPlay = true;
    private int _left;
    private readonly List<bool> _played = [];
    private readonly List<(bool Music, Passage Passage)> _opened = [];

    private Task Run(bool needsMusic, Action<ComparisonPlayer> steps, bool canJump = true) => wpf.Run(() =>
    {
        using var player = new ComparisonPlayer(needsMusic, () => _music, music =>
        {
            if (!canJump) return null;
            _opened.Add((music, new Passage()));
            return _opened[^1].Passage;
        }, on => _active = on) { ClockForTesting = () => _now, Elsewhere = () => _elsewhere, Left = () => _left++ };
        player.Start(Play);
        steps(player);
        return Task.CompletedTask;
    });

    private bool Play(bool a)
    {
        if (_canPlay) _played.Add(a);
        return _canPlay;
    }

    private void Wait(ComparisonPlayer player, double seconds)
    {
        _now += TimeSpan.FromSeconds(seconds);
        player.Tick();
    }

    [Fact]
    public Task Repeats_the_same_passage_and_changes_sides() => Run(true, player =>
    {
        Assert.Null(player.Playing);
        Assert.False(_active);
        player.Listen(true);
        Assert.True(_active);
        for (var i = 0; i < 4; i++) Wait(player, 4.2);
        Assert.Equal([true, false, true, false, true], _played);
        Assert.Equal(5, Assert.Single(_opened).Passage.Restarts);
        player.Start(Play);
        Assert.Equal(1, _opened[0].Passage.Rounds); // The next round has the next four seconds.
        Assert.False(player.CanAnswer);
        player.Stop();
        Assert.True(_opened[0].Passage.Disposed);
        Assert.False(_active);
        player.Listen(true); // Nothing to play.
        Assert.Equal(5, _played.Count);
    });

    [Fact]
    public Task A_change_goes_on_from_the_same_moment() => Run(true, player =>
    {
        player.Listen(true);
        Wait(player, 4.2);
        Wait(player, 3.2);
        Assert.True(player.CanAnswer);
        player.Refresh();
        Assert.Equal([true, false, false], _played);
        Assert.Equal(2, _opened[0].Passage.Restarts); // It doesn't start over.
        Assert.Equal(0.75, player.Progress, 2);
        Assert.False(player.CanAnswer);
        Wait(player, 1);
        Assert.Equal(1, player.Heard(false).TotalSeconds, 1); // Only what was heard since.
        Wait(player, 4.2);
        Assert.False(player.CanAnswer);
        Wait(player, 2.2);
        Assert.True(player.CanAnswer);
        _canPlay = false;
        player.Refresh();
        Assert.True(player.Failed);
        Assert.Null(player.Playing);
    });

    [Fact]
    public Task Needs_two_seconds_of_each() => Run(true, player =>
    {
        player.Listen(true);
        Wait(player, 1.2);
        player.Listen(false);
        Assert.False(player.Auto);
        Wait(player, 2.2);
        Assert.False(player.CanAnswer); // One second of A.
        player.Listen(true);
        Wait(player, 1.1);
        Assert.False(player.CanAnswer);
        Wait(player, 0.2);
        Assert.True(player.CanAnswer);
        Wait(player, 4);
        Assert.True(player.Playing); // It repeats A until the user changes.
        player.SetAuto(true);
        Wait(player, 4.2);
        Assert.False(player.Playing);
    });

    [Fact]
    public Task Goes_on_live_if_the_player_cant_jump() => Run(true, player =>
    {
        player.Listen(true);
        Assert.False(player.SameSample);
        Assert.False(player.CanChooseSample);
        Wait(player, 4);
        Assert.False(player.Playing);
        Wait(player, 2);
        Assert.True(player.CanAnswer);
    }, canJump: false);

    [Fact]
    public Task Goes_on_live_if_a_jump_fails() => Run(true, player =>
    {
        player.Listen(true);
        Assert.True(player.SameSample);
        _opened[0].Passage.Works = false;
        Wait(player, 4.2);
        Assert.False(player.Playing);
        Assert.False(player.SameSample);
        Assert.False(player.Failed);
        Wait(player, 4);
        Assert.Single(_opened); // It doesn't insist.
    });

    [Fact]
    public Task The_user_can_let_the_music_go_on() => Run(true, player =>
    {
        player.Listen(true);
        player.SetSameSample(false);
        Assert.False(player.SameSample);
        Wait(player, 4);
        Assert.Equal(1, _opened[0].Passage.Restarts);
        player.SetSameSample(true);
        Assert.True(player.SameSample);
        Assert.Equal(2, _opened[0].Passage.Restarts);
    });

    [Fact]
    public Task Waits_for_paused_music() => Run(true, player =>
    {
        player.Listen(true);
        _music = null;
        player.MusicChanged();
        Wait(player, 0.3);
        _music = "one"; // It only jumped.
        player.MusicChanged();
        Wait(player, 0.8);
        Assert.False(player.Paused);
        _music = null;
        player.MusicChanged();
        Wait(player, 0.8);
        Assert.True(player.Paused);
        Assert.Null(player.Playing);
        player.Listen(false);
        Assert.Null(player.Playing);
        _music = "one";
        player.MusicChanged();
        Wait(player, 0.8);
        Assert.False(player.Paused);
        Assert.False(player.Playing); // The one chosen meanwhile.
    });

    [Fact]
    public Task Another_song_has_its_own_passage() => Run(false, player =>
    {
        player.Listen(true);
        _music = "two";
        player.MusicChanged();
        Wait(player, 0.8);
        Assert.True(_opened[0].Passage.Disposed);
        Assert.Single(_opened); // The player may still say where the last song was.
        Assert.True(player.Playing);
        Wait(player, 4);
        Assert.Equal(2, _opened.Count);
        Assert.True(player.SameSample);
        _music = null; // Then the app's own sample.
        player.MusicChanged();
        Wait(player, 0.8);
        Assert.False(_opened[^1].Music);
        Assert.False(player.CanChooseSample);
        Assert.NotNull(player.Playing);
    });

    [Fact]
    public Task Tells_when_it_cant_play() => Run(false, player =>
    {
        _music = null;
        player.Listen(true);
        Assert.False(player.Failed);
        _canPlay = false;
        player.Listen(false);
        Assert.True(player.Failed);
        Assert.Null(player.Playing);
        _canPlay = true;
        player.Listen(false);
        Assert.False(player.Failed);
        _opened[0].Passage.Works = false; // The output is gone, and there's no music to go on with.
        player.Listen(true);
        Assert.True(player.Failed);
    });

    // ---------- One song, one passage, one round of listening ----------

    /// <summary>The song or the source is another one now, and the app was told.</summary>
    private void Music(ComparisonPlayer player, string? song)
    {
        _music = song;
        player.MusicChanged();
    }

    [Fact]
    public Task AFromSpotifyAndBFromSampleCannotUnlockVote() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 2.4);
        Music(player, null);
        Wait(player, 0.8);
        Assert.False(_opened[^1].Music);
        player.Listen(false);
        Wait(player, 2.4);
        Assert.False(player.CanAnswer);
        player.Listen(true);
        Wait(player, 2.3);
        Assert.True(player.CanAnswer); // Both from the sample.
    });

    [Fact]
    public Task ANewSongMustNotInheritBothVotes() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 4.4);
        Wait(player, 2.4);
        Assert.True(player.CanAnswer);
        Music(player, "two");
        Wait(player, 0.8);
        Assert.False(player.CanAnswer);
        Wait(player, 4);
        Wait(player, 4.2);
        Wait(player, 2.3);
        Assert.True(player.CanAnswer);
    });

    [Fact]
    public Task NewSongAfterPauseMustNotSeekThePreviousSongPosition() => Run(true, player =>
    {
        player.Listen(true);
        Wait(player, 2.4);
        var old = _opened.Single().Passage;
        Music(player, null);
        Wait(player, 0.8);
        Assert.True(player.Paused);
        Music(player, "two");
        Wait(player, 0.8);
        Assert.False(player.Paused);
        Assert.True(old.Disposed);
        Assert.True(player.Playing);
        Assert.Equal(TimeSpan.Zero, player.Heard(true)); // That was the other song.
        Wait(player, 2.2);
        player.Listen(false);
        Assert.Equal(1, old.Restarts);
        Assert.Equal(2, _opened.Count);
    });

    [Fact]
    public Task No_vote_while_a_change_of_song_is_pending() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 4.2);
        Wait(player, 2.3);
        Assert.True(player.CanAnswer);
        _music = "two"; // Even before the app is told.
        Assert.False(player.CanAnswer);
        player.MusicChanged();
        Wait(player, 0.3);
        Assert.False(player.CanAnswer);
    });

    [Fact]
    public Task A_side_chosen_while_the_song_changes_doesnt_jump_the_new_one() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 3.9);
        Music(player, "two");
        player.Listen(false);
        Wait(player, 0.5); // Without the change, B would have started over by itself here.
        player.Listen(true);
        player.Listen(false);
        Assert.Equal(1, _opened.Single().Passage.Restarts);
        Wait(player, 0.5);
        Assert.True(_opened.Single().Passage.Disposed);
        Assert.False(player.Playing); // What the user chose goes on.
        Wait(player, 4.1);
        Assert.Equal(2, _opened.Count);
    });

    [Fact]
    public Task Songs_that_change_fast_get_one_passage_for_the_last_one() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 1);
        foreach (var song in new[] { "two", "three", "four" })
        {
            Music(player, song);
            Wait(player, 0.5);
        }
        Assert.Single(_opened);
        Assert.Equal(1, _opened[0].Passage.Restarts);
        for (var i = 0; i < 10; i++) Wait(player, 1);
        Assert.Equal(2, _opened.Count);
        Assert.False(_opened[1].Passage.Disposed);
    });

    [Fact]
    public Task The_same_song_goes_on_after_a_pause() => Run(true, player =>
    {
        player.Listen(true);
        Wait(player, 2.4);
        Music(player, null);
        Wait(player, 0.8);
        Assert.Equal(2.2, player.Heard(true).TotalSeconds, 1); // The silence until it was sure isn't listening.
        Wait(player, 30);
        Music(player, "one");
        Wait(player, 0.8);
        Assert.True(player.Playing); // By itself, from the start of the passage.
        Assert.Equal(2, _opened[0].Passage.Restarts);
        Wait(player, 4.2);
        Assert.False(player.Playing); // It goes on changing sides.
        Wait(player, 2.3);
        Assert.True(player.CanAnswer);
        Assert.False(Assert.Single(_opened).Passage.Disposed);
        Assert.Equal(3, _opened[0].Passage.Restarts);
    });

    [Fact]
    public Task After_a_pause_it_stays_on_the_side_the_user_chose() => Run(true, player =>
    {
        player.Listen(true);
        player.Listen(false);
        Wait(player, 1);
        Music(player, null);
        Wait(player, 0.8);
        Music(player, "one");
        Wait(player, 0.8);
        Assert.False(player.Auto);
        Assert.False(player.Playing);
        Wait(player, 4.2);
        Assert.False(player.Playing);
    });

    [Fact]
    public Task Another_song_after_a_pause_plays_by_itself_without_the_old_votes() => Run(true, player =>
    {
        player.Listen(true);
        Wait(player, 4.2);
        Wait(player, 2.3);
        Assert.True(player.CanAnswer);
        Music(player, null);
        Wait(player, 0.8);
        Music(player, "two");
        Wait(player, 0.8);
        Assert.False(player.Playing);
        Assert.True(player.Auto);
        Assert.False(player.CanAnswer);
        Assert.True(_opened.Single().Passage.Disposed);
        for (var i = 0; i < 3; i++) Wait(player, 4.2);
        Assert.Equal(2, _opened.Count);
        Assert.True(player.CanAnswer);
    });

    [Fact]
    public Task Nothing_starts_after_a_pause_if_nothing_played_before() => Run(true, player =>
    {
        Music(player, null);
        Wait(player, 0.8);
        Music(player, "one");
        Wait(player, 0.8);
        Assert.Null(player.Playing);
        Assert.Empty(_played);
    });

    // ---------- Spotify Connect: it plays on another device, and Windows says it plays here ----------

    private void Elsewhere(ComparisonPlayer player, bool away)
    {
        (_elsewhere, _music) = (away, away ? null : "one");
        player.MusicChanged();
    }

    [Fact]
    public Task Music_that_moves_to_another_device_ends_what_was_heard() => Run(true, player =>
    {
        player.Listen(true);
        Wait(player, 4.2);
        Wait(player, 2.3);
        Assert.True(player.CanAnswer);
        Elsewhere(player, true);
        Assert.False(player.CanAnswer); // At once.
        Wait(player, 0.8);
        Assert.True(player.Paused);
        Assert.True(player.IsElsewhere);
        Assert.Equal((false, 1), (_active, _left)); // The usual sound is back.
        Assert.True(_opened.Single().Passage.Disposed);
        var restarts = _opened[0].Passage.Restarts;
        for (var i = 0; i < 5; i++) Wait(player, 4.2);
        Assert.Equal(restarts, _opened[0].Passage.Restarts);
        Assert.Equal((2, 1), (_played.Count, _left));

        Elsewhere(player, false); // The same title and artist.
        Wait(player, 0.8);
        Assert.False(player.Playing); // By itself.
        Assert.True(_active);
        Assert.Equal((TimeSpan.Zero, TimeSpan.Zero), (player.Heard(true), player.Heard(false)));
        Assert.False(player.CanAnswer);
        for (var i = 0; i < 3; i++) Wait(player, 4.2);
        Assert.Equal(2, _opened.Count); // Its position is asked for again.
        Assert.True(player.CanAnswer);
    });

    [Fact]
    public Task A_pause_that_ends_on_another_device_ends_what_was_heard_too() => Run(true, player =>
    {
        player.Listen(true);
        Wait(player, 2.4);
        Music(player, null);
        Wait(player, 0.8);
        Assert.Equal(0, _left);
        Assert.True(player.Heard(true) > TimeSpan.Zero);
        Elsewhere(player, true);
        Wait(player, 0.8);
        Assert.Equal(1, _left);
        Assert.Equal(TimeSpan.Zero, player.Heard(true));
    });

    [Fact]
    public Task A_stream_that_stops_for_an_instant_isnt_another_device() => Run(true, player =>
    {
        player.Listen(true);
        Wait(player, 1.2);
        Elsewhere(player, true);
        Wait(player, 0.5);
        Elsewhere(player, false);
        Wait(player, 0.8);
        Assert.False(player.Paused);
        Assert.Equal(0, _left);
        Assert.Equal(1.8, player.Heard(true).TotalSeconds, 1);
        Assert.False(Assert.Single(_opened).Passage.Disposed);
    });

    [Fact]
    public Task A_comparison_that_has_a_sample_goes_on_with_it() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 1.2);
        Elsewhere(player, true);
        Wait(player, 0.8);
        Assert.False(_opened[^1].Music);
        Assert.True(player.Playing);
        Assert.False(player.Paused);
        Assert.Equal(0, _left);
    });

    [Fact]
    public Task A_player_that_blinks_when_it_jumps_loses_nothing() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 1.2);
        Music(player, null);
        Wait(player, 0.3);
        Music(player, "one");
        Wait(player, 1);
        Wait(player, 0.1);
        Assert.Equal(2.1, player.Heard(true).TotalSeconds, 1); // All but the blink.
        Assert.Equal(1, Assert.Single(_opened).Passage.Restarts);
    });

    [Fact]
    public Task A_song_that_changes_between_rounds_has_its_own_passage() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 1);
        player.Start(Play);
        Music(player, "two");
        player.Listen(true);
        Wait(player, 3);
        Assert.Equal(1, _opened[0].Passage.Restarts);
        Wait(player, 4.1);
        Assert.Equal(2, _opened.Count);
    });

    [Fact]
    public Task A_sample_that_stops_sounding_wasnt_heard() => Run(false, player =>
    {
        _music = null;
        player.MusicChanged();
        Wait(player, 0.8);
        player.Listen(true);
        Wait(player, 2.3);
        player.Listen(false);
        Wait(player, 2.3);
        Assert.True(player.CanAnswer);
        _opened[^1].Passage.Failed = true;
        Wait(player, 0.05);
        Assert.True(player.Failed);
        Assert.Null(player.Playing);
        Assert.False(player.CanAnswer);
        Assert.Equal(TimeSpan.Zero, player.Heard(false));
    });

    [Fact]
    public Task A_song_goes_on_live_if_its_player_refuses_the_jump_later() => Run(false, player =>
    {
        player.Listen(true);
        Wait(player, 1.2);
        _opened[0].Passage.Failed = true;
        Wait(player, 0.05);
        Assert.False(player.SameSample);
        Assert.False(player.Failed);
        Assert.True(player.Playing);
        Wait(player, 4);
        Assert.False(player.Playing);
        Assert.Single(_opened);
    });

    [Fact]
    public async Task A_song_passage_only_asks_for_its_own_song()
    {
        var (asked, answer, plays) = (new List<double>(), new TaskCompletionSource<bool>(), true);
        SongPassage Open() => new(position =>
        {
            if (!plays) return null;
            asked.Add(position.TotalSeconds);
            return answer.Task;
        }, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(200));
        using var passage = Open();
        Assert.True(passage.Restart());
        Assert.True(passage.Restart());
        passage.Next();
        Assert.True(passage.Restart());
        Assert.Equal([56, 56, 60], asked);
        plays = false; // The player already has another song, though the rest of the app doesn't know yet.
        Assert.False(passage.Restart());
        Assert.Equal(3, asked.Count);

        plays = true;
        var old = Open();
        Assert.True(old.Restart());
        old.Dispose();
        Assert.False(old.Restart());
        Assert.Equal(4, asked.Count);
        var next = Open();
        var late = answer;
        answer = new();
        Assert.True(next.Restart());
        late.SetResult(false); // The old one was refused, long after it stopped mattering.
        await Task.Yield();
        Assert.True(next.Restart());
        Assert.False(next.Failed);
    }

    [Fact]
    public void Measures_its_own_sample() => Assert.Equal(10, AutoEqController.SampleReading.Value!.Bands.Count);
}

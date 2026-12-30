using System.Windows.Controls;
using AutoEqualizer.Core.Personalization;
using static AutoEqualizer.SoundDna.Tests.TestDialog;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class RoundTests(WpfThread wpf)
{
    [Fact]
    public Task Opening_while_Spotify_is_already_remote_explains_the_sample() => wpf.Run(() => Show(async d =>
    {
        Assert.Contains("another device", d.Text("SongText"));
        Assert.False(d.Window.UseSong.IsEnabled);
        Assert.True(d.Window.UseSample.IsChecked);

        (d.Song, d.Elsewhere) = (("Low Tide", "Marlow Kane"), false);
        d.Window.OnMusicChanged();
        await Idle();
        Assert.True(d.Window.UseSong.IsChecked);
        Assert.DoesNotContain("another device", d.Text("SongText"));
    }, remote: true));

    [Fact]
    public Task Start_plays_the_first_round_by_itself() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            Assert.True(d.Shows("IntroStep"));
            Assert.False(d.Shows("RoundStep"));
            Assert.False(d.Shows("SaveButton"));
            Assert.Empty(d.Calls);

            d.Queue("StartButton");
            d.Queue("StartButton");
            await Idle();

            Assert.False(d.Shows("IntroStep"));
            Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));
            Assert.Equal("Low Tide · Marlow Kane · " + Speakers, d.Text("RoundOutput"));
            Assert.Equal(("A", "B"), (d.Text("NameA"), d.Text("NameB")));
            Assert.True(d.Playing);
            Assert.True(d.Active);
            Assert.False(d.Shows("BlindToggle")); // It's always blind.
            Assert.True(d.Shows("Loudness"));

            await d.Wait(4.2);
            Assert.False(d.Playing); // It changes by itself.
            Assert.False(d.CanVote);
            await d.Wait(2.2);
            Assert.True(d.CanVote);
            Assert.StartsWith("If you can’t tell", d.Tip);
        });
        Assert.Equal(2, dialog.Calls.Count);
        Assert.False(dialog.Active);
        Assert.NotEqual(true, dialog.Result);
    });

    [Fact]
    public Task The_song_is_the_source_unless_the_user_or_the_silence_says_otherwise() => wpf.Run(() => Show(async d =>
    {
        async Task Music((string, string)? song)
        {
            d.Song = song;
            d.Window.OnMusicChanged();
            await Idle();
        }
        (bool, bool?, bool?) Sources() => (d.Window.UseSong.IsEnabled, d.Window.UseSong.IsChecked, d.Window.UseSample.IsChecked);

        Assert.Equal("Your song: Low Tide", d.Text("SongTitle"));
        Assert.Equal((true, true, false), Sources());
        await Music(null);
        Assert.Equal((false, false, true), Sources());
        Assert.StartsWith("Nothing is playing", d.Text("SongText"));
        await Music(("Copper Wire", "Hollow Pines"));
        Assert.Equal("Your song: Copper Wire", d.Text("SongTitle"));
        Assert.Equal((true, true, false), Sources());

        ((System.Windows.Automation.Provider.ISelectionItemProvider)System.Windows.Automation.Peers.UIElementAutomationPeer
            .CreatePeerForElement(d.Window.UseSample).GetPattern(System.Windows.Automation.Peers.PatternInterface.SelectionItem)).Select();
        await Idle();
        await Music(("Low Tide", "Marlow Kane"));
        Assert.Equal((true, false, true), Sources());

        await d.Click("StartButton");
        Assert.True(d.Window.Player!.SampleChosen);
        Assert.Equal("Built-in sample · " + Speakers, d.Text("RoundOutput"));
        await Music(null);
        await d.Wait(1);
        Assert.True(d.Playing); // The sample doesn't need the music.
        await d.Rounds(12);
        Assert.False(d.Playing); // And the result goes on with it.
        Assert.Single(d.Previews);
    }));

    [Fact]
    public Task A_round_waits_while_the_music_is_paused() => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        await d.Hear("A");
        d.Song = null;
        d.Window.OnMusicChanged();
        await d.Wait(1);
        Assert.Null(d.Playing);
        Assert.Contains("paused", d.Tip);
        Assert.False(d.CanPress("ListenA"));

        d.Song = ("Copper Wire", "Hollow Pines");
        d.Window.OnMusicChanged();
        await d.Wait(1);
        Assert.Equal("Copper Wire · Hollow Pines · " + Speakers, d.Text("RoundOutput"));
        Assert.True(d.Playing); // Without pressing anything.
        await d.Hear("B");
        Assert.False(d.CanVote); // A was heard in another song.
        await d.Hear("A");
        Assert.True(d.CanVote);
        Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));
    }));

    [Fact]
    public Task Tells_that_the_music_plays_on_another_device() => wpf.Run(() => Show(async d =>
    {
        async Task Away(bool away)
        {
            (d.Elsewhere, d.Song) = (away, away ? null : ("Low Tide", "Marlow Kane"));
            d.Window.OnMusicChanged();
            if (d.Window.Player is null) await Idle();
            else await d.Wait(1);
        }
        await Away(true);
        Assert.Contains("another device", d.Text("SongText"));
        Assert.True(d.Window.UseSample.IsChecked);
        await Away(false);
        await d.Click("StartButton");
        await d.Hear("A");
        await d.Hear("B");
        Assert.True(d.CanVote);
        await Away(true);
        Assert.False(d.CanVote);
        Assert.Contains("another device", d.Tip);
        Assert.False(d.CanPress("ListenA"));
        await Away(false);
        Assert.NotNull(d.Playing);
        Assert.False(d.CanVote);
        Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));
    }));

    [Fact]
    public Task Twelve_rounds_lead_to_the_result() => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        for (var round = 1; round <= 12; round++)
        {
            Assert.Equal($"Round {round} · Up to 12", d.Text("RoundHeading"));
            Assert.Equal(12, d.Window.Steps.Children.Count);
            Assert.Equal(12 - round, d.Window.Steps.Children.OfType<Border>().Skip(round).Count(step => step.Background != ((Border)d.Window.Steps.Children[0]).Background));
            Assert.False(d.CanVote);
            Assert.False(d.Shows("ResultStep"));

            await d.Hear("A");
            await d.Hear("B");
            var (a, b) = (d.Auditions[^2], d.Auditions[^1]);
            Assert.NotEqual(a.Gains, b.Gains);
            await d.Click("VoteA");
        }
        Assert.True(d.Shows("ResultStep"));
        Assert.False(d.Shows("RoundStep"));
        Assert.True(d.CanPress("SaveButton"));
        Assert.Equal(24, d.Auditions.Count);
        Assert.Empty(d.Saves);
    }));

    [Fact]
    public Task Six_indistinguishable_rounds_show_the_result_without_saving() => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult(Voters.NoDifference);
        Assert.Equal(12, d.Auditions.Count);
        Assert.True(Assert.Single(d.Previews).Profile.IsNeutral);
        Assert.Empty(d.Saves);
    }));

    [Fact]
    public Task Voting_needs_two_seconds_of_both() => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        await d.Hear("A");
        await d.Click("ListenA");
        await d.Wait(2.3);
        Assert.False(d.CanVote);
        Assert.Same(d.Auditions[0], d.Auditions[1]);

        await d.Click("ListenB");
        await d.Wait(1);
        Assert.False(d.CanVote);
        Assert.StartsWith("Listen to each one", d.Tip);
        await d.Wait(1.3);
        Assert.True(d.CanPress("VoteA") && d.CanPress("VoteB") && d.CanPress("VoteNone"));
        Assert.NotEqual(d.Auditions[0].Gains, d.Auditions[2].Gains);

        await d.Click("VoteNone");
        Assert.Equal("Round 2 · Up to 12", d.Text("RoundHeading"));
        Assert.False(d.CanVote);
    }));

    [Theory]
    [InlineData("A", "B")]
    [InlineData("B", "A")]
    public Task A_failed_audition_keeps_voting_locked_until_a_retry_works(string failing, string other) => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        await d.Hear(other);

        d.OnAudition = () => false;
        await d.Click("Listen" + failing);
        await d.Click("Listen" + failing);
        Assert.StartsWith("Couldn’t play it", d.Tip);
        Assert.Null(d.Playing);
        Assert.False(d.CanVote);
        Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));

        d.OnAudition = () => true;
        await d.Hear(failing);
        Assert.DoesNotContain("Couldn’t", d.Tip);
        Assert.True(d.CanVote);
        Assert.Same(d.Auditions[^3], d.Auditions[^2]);
        Assert.Same(d.Auditions[^3], d.Auditions[^1]); // The retry plays what failed, not a new pair.

        await d.Click("VoteA");
        Assert.Equal("Round 2 · Up to 12", d.Text("RoundHeading"));
    }));

    [Theory]
    [InlineData("VoteA")]
    [InlineData("VoteB")]
    [InlineData("VoteNone")]
    public Task A_double_click_votes_once(string vote) => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        await d.Hear("A");
        await d.Hear("B");

        d.Queue(vote);
        d.Queue(vote);
        await Idle();

        Assert.Equal("Round 2 · Up to 12", d.Text("RoundHeading"));
        Assert.False(d.CanVote);
        Assert.Equal(3, d.Auditions.Count); // The next round started.
    }));

    [Fact]
    public Task A_double_click_on_the_last_vote_shows_the_result_once() => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        await d.Rounds(PreferenceSession.TotalRounds - 1, (_, _) => "VoteA");
        await d.Hear("A");
        await d.Hear("B");

        d.Queue("VoteA");
        d.Queue("VoteA");
        await Settle();

        Assert.True(d.Shows("ResultStep"));
        Assert.Single(d.Previews);
    }));

    [Fact]
    public Task A_double_click_on_Listen_replays_the_same_version() => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        d.Queue("ListenA");
        d.Queue("ListenA");
        await Idle();

        Assert.False(d.CanVote);
        Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));
        Assert.All(d.Auditions, preset => Assert.Same(d.Auditions[0], preset));
    }));

    [Fact]
    public Task Clicks_while_the_host_is_busy_with_an_audition_are_ignored() => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        await d.Hear("A");
        await d.Hear("B");

        d.OnAudition = () =>
        {
            d.OnAudition = () => true;
            d.Queue("VoteA");
            d.Queue("ListenB");
            PumpInCallback();
            return true;
        };
        await d.Click("ListenA");

        Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));
        Assert.True(d.Playing);
        Assert.Equal(3, d.Auditions.Count);
        Assert.True(d.CanVote);
    }));
}

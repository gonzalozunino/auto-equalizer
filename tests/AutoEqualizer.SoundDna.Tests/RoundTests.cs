using System.Windows.Controls;
using AutoEqualizer.Core.Personalization;
using static AutoEqualizer.SoundDna.Tests.TestDialog;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class RoundTests(WpfThread wpf)
{
    [Fact]
    public Task Nothing_plays_until_Listen_is_pressed() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            Assert.True(d.Shows("IntroStep"));
            Assert.False(d.Shows("RoundStep"));
            Assert.False(d.Shows("SaveButton"));

            d.Queue("StartButton");
            d.Queue("StartButton");
            await Idle();

            Assert.False(d.Shows("IntroStep"));
            Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));
        });
        Assert.Empty(dialog.Calls);
        Assert.NotEqual(true, dialog.Result);
    });

    [Fact]
    public Task Twelve_rounds_lead_to_the_result() => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        for (var round = 1; round <= 12; round++)
        {
            Assert.Equal($"Round {round} · Up to 12", d.Text("RoundHeading"));
            Assert.Equal(round - 1, d.Find<ProgressBar>("Progress").Value);
            Assert.False(d.CanVote);
            Assert.False(d.Shows("ResultStep"));
            Assert.Equal("", d.Error);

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

    [Theory]
    [InlineData("A", "B")]
    [InlineData("B", "A")]
    public Task Voting_needs_both_versions(string first, string second) => wpf.Run(() => Show(async d =>
    {
        await d.Click("StartButton");
        Assert.False(d.CanVote);

        await d.Hear(first);
        await d.Hear(first);
        Assert.False(d.CanVote);
        Assert.Same(d.Auditions[0], d.Auditions[1]);

        await d.Hear(second);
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
        await d.Hear(failing);
        await d.Hear(failing);
        Assert.Contains($"Couldn't play version {failing}", d.Error);
        Assert.False(d.CanVote);
        Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));

        d.OnAudition = () => true;
        await d.Hear(failing);
        Assert.Equal("", d.Error);
        Assert.True(d.CanVote);
        Assert.Equal(4, d.Auditions.Count);
        Assert.Same(d.Auditions[1], d.Auditions[2]);
        Assert.Same(d.Auditions[1], d.Auditions[3]); // The retry plays what failed, not a new pair.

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
        Assert.Equal(2, d.Auditions.Count);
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
        await d.Hear("A");

        Assert.Equal("Round 1 · Up to 12", d.Text("RoundHeading"));
        Assert.Equal(3, d.Auditions.Count);
        Assert.True(d.CanVote);
    }));
}

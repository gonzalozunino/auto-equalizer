using AutoEqualizer.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using static AutoEqualizer.SoundDna.Tests.TestDialog;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class ResultTests(WpfThread wpf)
{
    [Fact]
    public Task No_preference_gives_a_neutral_profile() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult(Voters.NoDifference);
            Assert.Equal("No clear preference found", d.Text("ResultHeading"));
            Assert.Contains("changes nothing", d.Text("ResultText"));
            await d.Click("SaveButton");
        });
        Assert.True(dialog.Result);
        Assert.True(Assert.Single(dialog.Saves).Profile.IsNeutral);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Steady_answers_give_a_profile_that_follows_them(bool warm) => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult(warm ? Voters.Warm : Voters.Bright);

        Assert.Equal("Your sound profile", d.Text("ResultHeading"));
        Assert.Contains(Speakers, d.Text("ResultText"));
        var shown = Assert.Single(d.Previews);
        Assert.True(shown is { After: true, Intensity: 1 });
        Assert.False(shown.Profile.IsNeutral);
        var (bass, treble) = (shown.Profile.OffsetsDb[0], shown.Profile.OffsetsDb[EqBands.Count - 1]);
        Assert.True(warm ? bass > 0 && treble < 0 : bass < 0 && treble > 0, $"Bass {bass} dB, treble {treble} dB.");
    }));

    [Fact]
    public Task Before_and_After_play_what_they_say() => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult();
        var profile = d.Previews[0].Profile;

        await d.Click("BeforeButton");
        Assert.False(d.Previews[^1].After);
        Assert.True(d.Playing);
        Assert.Equal(("Original", "Playing"), (d.Text("NameA"), d.Text("WordA")));

        await d.Click("AfterButton");
        Assert.True(d.Previews[^1].After);
        Assert.False(d.Playing);
        Assert.Equal(("My Sound", "Playing"), (d.Text("NameB"), d.Text("WordB")));

        Assert.Equal(3, d.Previews.Count);
        Assert.All(d.Previews, preview =>
        {
            Assert.Same(profile, preview.Profile);
            Assert.Equal(1, preview.Intensity);
        });
        Assert.Empty(d.Saves);
    }));

    [Theory]
    [InlineData("BeforeButton")]
    [InlineData("AfterButton")]
    public Task A_failed_preview_shows_an_error_until_a_retry_works(string button) => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult();
        d.OnCompare = () => false;
        await d.Click(button);
        Assert.StartsWith("Couldn’t play it", d.Tip);
        Assert.Null(d.Playing);

        d.OnCompare = () => true;
        await d.Click(button);
        Assert.False(d.Shows("Tip"));
        Assert.Equal(button == "BeforeButton", d.Playing);
        Assert.Equal(button == "AfterButton", d.Previews[^1].After);
    }));

    [Fact]
    public Task Slider_changes_in_a_row_become_one_first_and_one_final_preview() => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult();
        d.Drag(90, 72, 55, 41, 37);
        Assert.Equal([1, 0.9], d.Previews.Select(preview => preview.Intensity));
        Assert.Equal("37%", d.Text("IntensityText"));

        await Settle();
        Assert.Equal([1, 0.9, 0.37], d.Previews.Select(preview => preview.Intensity));
        Assert.All(d.Previews, preview => Assert.True(preview.After));
    }));

    [Fact]
    public Task A_long_drag_keeps_playing_but_at_most_ten_times_a_second() => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult();
        for (var percent = 99; percent >= 20; percent--)
        {
            d.Drag(percent);
            await Task.Delay(8);
        }
        await Settle();

        var played = d.Previews.Skip(1).ToList();
        Assert.Equal(0.2, played[^1].Intensity);
        Assert.True(played.Count >= 3, $"Only {played.Count} previews during the drag.");
        Assert.All(played.Zip(played.Skip(1)), pair =>
        {
            var gap = (pair.Second.At - pair.First.At).TotalMilliseconds;
            Assert.True(gap >= 100, $"Two previews {gap:0.0} ms apart.");
            Assert.True(pair.Second.Intensity < pair.First.Intensity, "A preview went back to an older value.");
        });
    }));

    [Fact]
    public Task The_slider_keeps_Before_playing_when_Before_was_chosen() => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult();
        await d.Click("BeforeButton");
        d.Drag(80, 55);
        await Settle();
        Assert.True(d.Previews[^1] is { After: false, Intensity: 0.55 });
    }));

    [Fact]
    public Task A_value_set_while_the_host_is_busy_still_plays() => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult();
        d.OnCompare = () =>
        {
            d.OnCompare = () => true;
            d.Drag(64);
            PumpPastAWaitingPreview();
            Assert.Equal(2, d.Previews.Count); // Never one preview inside another.
            return true;
        };
        await d.Click("AfterButton");
        await Settle();

        Assert.Equal([1, 1, 0.64], d.Previews.Select(preview => preview.Intensity));
        Assert.Equal("64%", d.Text("IntensityText"));
    }));

    [Theory]
    [InlineData("VoteA", "You picked My Sound.", true)]
    [InlineData("VoteB", "You picked the original. Lower the intensity, or discard it.", false)]
    [InlineData("VoteNone", "You couldn’t tell them apart. Either one is fine for you.", false)]
    public Task Blind_mode_takes_one_vote_and_changes_nothing_in_the_profile(string vote, string says, bool saves) => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            var save = d.Find<Button>("SaveButton");
            await d.GoToResult();
            Assert.False(d.Shows("Votes")); // The names are in view.
            Assert.Equal(ControlAppearance.Primary, save.Appearance);

            d.Window.Comparing!.ChangeIsAForTesting = () => true;
            d.Find<ToggleSwitch>("BlindToggle").IsChecked = true;
            await Idle();
            Assert.Equal(("A", "B"), (d.Text("NameA"), d.Text("NameB")));
            Assert.Equal(ControlAppearance.Secondary, save.Appearance);
            await d.Hear("A");
            await d.Hear("B");
            Assert.Equal([true, false], d.Previews.TakeLast(2).Select(preview => preview.After));
            await d.Click(vote);
            Assert.Equal(("A · My Sound", "B · Original"), (d.Text("NameA"), d.Text("NameB")));
            Assert.Equal(says, d.Window.ResultSides.ResultText.Text);
            Assert.Equal(saves ? ControlAppearance.Primary : ControlAppearance.Secondary, save.Appearance);
            Assert.False(d.Previews[^1].After); // Nothing changes until it's saved.
            Assert.Empty(d.Saves);
            await d.Click("SaveButton");
        });
        Assert.True(dialog.Result);
        Assert.Same(dialog.Previews[0].Profile, Assert.Single(dialog.Saves).Profile);
        Assert.Equal(1, dialog.Saves[0].Intensity);
    });
}

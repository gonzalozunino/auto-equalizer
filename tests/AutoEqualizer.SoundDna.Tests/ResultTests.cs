using AutoEqualizer.Core;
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
        Assert.Contains("Playing Original", d.Text("ResultStatus"));

        await d.Click("AfterButton");
        Assert.True(d.Previews[^1].After);
        Assert.Contains("Playing My Sound", d.Text("ResultStatus"));

        Assert.Equal(3, d.Previews.Count);
        Assert.All(d.Previews, preview =>
        {
            Assert.Same(profile, preview.Profile);
            Assert.Equal(1, preview.Intensity);
        });
        Assert.Empty(d.Saves);
    }));

    [Theory]
    [InlineData("BeforeButton", "Original")]
    [InlineData("AfterButton", "My Sound")]
    public Task A_failed_preview_shows_an_error_until_a_retry_works(string button, string name) => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult();
        d.OnCompare = () => false;
        await d.Click(button);
        Assert.Contains($"Couldn't play {name}", d.Error);
        Assert.DoesNotContain("Playing", d.Text("ResultStatus"));

        d.OnCompare = () => true;
        await d.Click(button);
        Assert.Equal("", d.Error);
        Assert.Contains($"Playing {name}", d.Text("ResultStatus"));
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
        Assert.Contains("37%", d.Text("ResultStatus"));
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
        Assert.Contains("64%", d.Text("ResultStatus"));
    }));
}

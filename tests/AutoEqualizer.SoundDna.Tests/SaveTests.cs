using static AutoEqualizer.SoundDna.Tests.TestDialog;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class SaveTests(WpfThread wpf)
{
    private const string NotSaved = "Couldn’t save your profile";
    private const string NotPlayed = "wasn’t saved, because My Sound couldn’t be played";

    [Fact]
    public Task Saving_right_after_dragging_plays_and_saves_the_final_value() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.Drag(90, 40, 63);
            Assert.Equal(0.9, d.Previews[^1].Intensity); // 63% is still waiting.
            await d.Click("SaveButton");
        });
        Assert.True(dialog.Result);
        Assert.Equal([1, 0.9, 0.63], dialog.Previews.Select(preview => preview.Intensity));
        var saved = Assert.IsType<Save>(dialog.Calls[^1]);
        Assert.Equal(0.63, saved.Intensity);
        Assert.Same(dialog.Previews[^1].Profile, saved.Profile);
        Assert.Single(dialog.Saves);
    });

    [Fact]
    public Task A_failed_After_at_81_percent_blocks_saving_until_it_plays() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.OnCompare = () => false;
            d.Drag(81);
            await Settle();
            Assert.StartsWith("Couldn’t play it", d.Tip);

            d.Queue("SaveButton");
            d.Queue("SaveButton");
            await Idle();
            Assert.Empty(d.Saves);
            Assert.True(d.IsOpen);
            Assert.Contains(NotPlayed, d.Error);
            Assert.True(d.Previews[^1] is { After: true, Intensity: 0.81 });
            Assert.Equal(81, d.Slider.Value);

            d.OnCompare = () => true;
            await d.Click("SaveButton");
        });
        Assert.True(dialog.Result);
        Assert.True(dialog.Calls[^2] is Preview { After: true, Intensity: 0.81 });
        Assert.Equal(0.81, Assert.Single(dialog.Saves).Intensity);
    });

    [Fact]
    public Task A_waiting_value_that_fails_to_play_is_not_saved() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.Drag(90, 81);
            d.OnCompare = () => false;
            await d.Click("SaveButton");
            Assert.True(d.IsOpen);
            Assert.Contains(NotPlayed, d.Error);
        });
        Assert.NotEqual(true, dialog.Result);
        Assert.Empty(dialog.Saves);
    });

    [Fact]
    public Task Hearing_Before_at_a_new_intensity_is_not_enough_to_save_it() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            await d.Click("BeforeButton");
            d.Drag(55);
            await Settle();
            d.OnCompare = () => !d.Previews[^1].After; // Only After fails.
            await d.Click("SaveButton");
            Assert.Empty(d.Saves);
            Assert.True(d.Previews[^2] is { After: true, Intensity: 0.55 });
            Assert.False(d.Previews[^1].After); // Back to the side on screen.
            Assert.True(d.Playing);
            Assert.Contains(NotPlayed, d.Error);

            d.OnCompare = () => true;
            await d.Click("SaveButton");
        });
        Assert.True(dialog.Result);
        Assert.Equal(0.55, Assert.Single(dialog.Saves).Intensity);
    });

    [Fact]
    public Task A_failed_Before_makes_Save_play_After_again() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.OnCompare = () => false;
            await d.Click("BeforeButton");
            d.OnCompare = () => true;
            await d.Click("SaveButton");
        });
        Assert.True(dialog.Result);
        Assert.Equal([true, false, true], dialog.Previews.Select(preview => preview.After));
        Assert.Single(dialog.Saves);
    });

    [Fact]
    public Task A_failed_save_stays_on_screen_while_previews_work() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.OnSave = () => false;
            await d.Click("SaveButton");
            Assert.True(d.IsOpen);
            Assert.Contains(NotSaved, d.Error);

            await d.Click("BeforeButton");
            Assert.Contains(NotSaved, d.Error);
            await d.Click("AfterButton");
            Assert.Contains(NotSaved, d.Error);
            d.Drag(85, 70);
            await Settle();
            Assert.Equal(0.7, d.Previews[^1].Intensity);
            Assert.Contains(NotSaved, d.Error);

            // A preview error has its own place.
            d.OnCompare = () => false;
            await d.Click("AfterButton");
            Assert.Contains(NotSaved, d.Error);
            Assert.StartsWith("Couldn’t play it", d.Tip);
            d.OnCompare = () => true;
            await d.Click("AfterButton");
            Assert.Contains(NotSaved, d.Error);
            Assert.False(d.Shows("Tip"));
            Assert.Single(d.Saves);

            d.OnSave = () => true;
            await d.Click("SaveButton");
        });
        Assert.True(dialog.Result);
        Assert.Equal([1, 0.7], dialog.Saves.Select(save => save.Intensity));
        Assert.Same(dialog.Saves[0].Profile, dialog.Saves[1].Profile);
    });

    [Fact]
    public Task A_double_click_saves_once() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.Queue("SaveButton");
            d.Queue("SaveButton");
            await Idle();
        });
        Assert.True(dialog.Result);
        Assert.Single(dialog.Saves);
    });

    [Fact]
    public Task Clicks_while_the_host_is_saving_are_ignored() => wpf.Run(async () =>
    {
        var dialog = await Show(async d =>
        {
            await d.GoToResult();
            d.OnSave = () =>
            {
                d.OnSave = () => true;
                d.Queue("SaveButton");
                d.Queue("BeforeButton");
                PumpInCallback();
                return true;
            };
            await d.Click("SaveButton");
        });
        Assert.True(dialog.Result);
        Assert.Single(dialog.Saves);
        Assert.Single(dialog.Previews);
    });

    [Fact]
    public Task A_value_set_during_a_failed_save_still_plays() => wpf.Run(() => Show(async d =>
    {
        await d.GoToResult();
        d.OnSave = () =>
        {
            d.Drag(48);
            PumpPastAWaitingPreview();
            return false;
        };
        await d.Click("SaveButton");
        await Settle();
        Assert.Equal([1, 0.48], d.Previews.Select(preview => preview.Intensity));
        Assert.Equal(1, Assert.Single(d.Saves).Intensity);
        Assert.Contains(NotSaved, d.Error);
    }));
}

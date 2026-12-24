using System.IO;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization.Learning;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class LearningSettingsTests(WpfThread wpf)
{
    private static async Task Fill(LearningHost h)
    {
        await h.Learn(Genre.Rock, bass: 2);
        h.Model.Answer(LearningScope.AllGenres);
        await h.Learn(Genre.Pop, treble: -2);
        h.Model.Hide();
        await TestDialog.Idle();
    }

    [Fact]
    public Task It_lists_the_amount_the_genre_and_where_it_applies() => wpf.Run(() => LearningHost.Show(async h =>
    {
        Assert.Equal("Nothing learned yet.", h.InSettings<TextBlock>("StateText").Text);
        await Fill(h);
        Assert.Equal([
            "More bass", "up to +0.5 dB · learned from Rock",
            "Less treble", "up to −0.5 dB · learned from Pop · not confirmed yet",
        ], h.RowTexts);
        Assert.Equal([false, true], h.InRows<RadioButton>("OnlyOption").Select(b => b.IsChecked == true));
        Assert.Equal([true, false], h.InRows<RadioButton>("AllOption").Select(b => b.IsChecked == true));
        Assert.Equal(["All genres, for more bass learned from Rock", "All genres, for less treble learned from Pop"],
            h.InRows<RadioButton>("AllOption").Select(b => UIElementAutomationPeer.CreatePeerForElement(b).GetName()));
        Assert.Equal(["Forget more bass in Rock", "Forget less treble in Pop"],
            h.InRows<Button>("ForgetButton").Select(b => UIElementAutomationPeer.CreatePeerForElement(b).GetName()));
        Assert.False(h.InSettings<TextBlock>("StateText").IsVisible);
    }));

    [Fact]
    public Task The_scope_changes_from_the_keyboard_and_the_focus_stays() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await Fill(h);
        h.InRows<RadioButton>("AllOption")[1].Focus();
        await h.Press(Key.Space);
        Assert.Equal(LearningScope.AllGenres, h.Model.Preferences[1].Scope);
        Assert.True(h.InRows<RadioButton>("AllOption")[1] is { IsChecked: true, IsKeyboardFocused: true });
        Assert.Equal("Less treble now applies to all genres.", h.InSettings<TextBlock>("NoticeText").Text);
        Assert.False(h.Card.IsVisible);

        await h.Click(h.InSettings<Button>("UndoButton"));
        Assert.False(h.Model.Preferences[1].Confirmed);
        Assert.True(h.InRows<RadioButton>("OnlyOption")[1].IsChecked);
    }));

    [Fact]
    public Task Pressing_the_checked_option_confirms_it() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await Fill(h);
        h.InRows<RadioButton>("OnlyOption")[1].Focus();
        await h.Press(Key.Space);
        Assert.Equal((LearningScope.ThisGenre, true), (h.Model.Preferences[1].Scope, h.Model.Preferences[1].Confirmed));
        Assert.Equal("Less treble stays in Pop only.", h.InSettings<TextBlock>("NoticeText").Text);
    }));

    [Fact]
    public Task Forgetting_one_or_all_can_be_undone() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await Fill(h);
        h.InRows<Button>("ForgetButton")[0].Focus();
        await h.Press(Key.Enter);
        Assert.Equal(["Less treble", "up to −0.5 dB · learned from Pop · not confirmed yet"], h.RowTexts);
        Assert.Equal("UndoButton", LearningHost.Focused);
        await h.Press(Key.Enter);
        Assert.Equal(4, h.RowTexts.Length);
        Assert.NotEqual("nothing", LearningHost.Focused);

        h.Window.Height = 260; // Undo is in view without scrolling, even when Settings is short.
        await h.Click(h.InSettings<Button>("ForgetAllButton"));
        var undo = LearningChecks.Area(h.InSettings<Button>("UndoButton"), h.Body);
        Assert.True(undo.Bottom < h.Body.ActualHeight, $"Undo is at {undo}, out of view.");
        Assert.Empty(h.RowTexts);
        Assert.Equal($"Forgot everything learned on {TestDialog.Speakers}.", h.InSettings<TextBlock>("NoticeText").Text);
        await h.Click(h.InSettings<Button>("UndoButton"));
        Assert.Equal(4, h.RowTexts.Length);
    }));

    [Fact]
    public Task Switching_off_hides_the_list_without_losing_it() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await Fill(h);
        var toggle = h.InSettings<ToggleButton>("Toggle");
        await h.Click(toggle);
        Assert.False(h.Model.Enabled);
        Assert.Empty(h.RowTexts);
        Assert.Equal("Off. 2 learned preferences are kept but not used, and you won't be asked anything.", h.InSettings<TextBlock>("StateText").Text);
        await h.Click(toggle);
        Assert.Equal(4, h.RowTexts.Length);
    }));

    [Fact]
    public Task A_change_that_cannot_be_saved_goes_back() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await Fill(h);
        h.BlockStorage();
        await h.Click(h.InRows<RadioButton>("AllOption")[1]);
        Assert.Equal("Couldn't save the change. Try again.", h.InSettings<TextBlock>("NoticeText").Text);
        Assert.False(h.InSettings<Button>("UndoButton").IsVisible);
        Assert.False(h.InRows<RadioButton>("AllOption")[1].IsChecked);
        Assert.True(h.InRows<RadioButton>("OnlyOption")[1].IsChecked);

        var toggle = h.InSettings<ToggleButton>("Toggle");
        await h.Click(toggle);
        Assert.True(toggle.IsChecked);
    }));

    [Fact]
    public Task Damaged_data_can_be_read_again_or_started_over() => wpf.Run(() => LearningHost.Show(async h =>
    {
        await Fill(h);
        var good = File.ReadAllText(h.DataFile);
        async Task Damage()
        {
            h.Model.Select(null, "");
            File.WriteAllText(h.DataFile, "damaged");
            h.Model.Select(LearningHost.Output, TestDialog.Speakers);
            await TestDialog.Idle();
        }

        await Damage();
        Assert.False(h.InSettings<ToggleButton>("Toggle").IsEnabled);
        await h.Click(h.InSettings<Button>("RetryButton"));
        Assert.Equal("It still can't be read.", h.InSettings<TextBlock>("NoticeText").Text);
        File.WriteAllText(h.DataFile, good);
        await h.Click(h.InSettings<Button>("RetryButton"));
        Assert.Equal(4, h.RowTexts.Length);

        await Damage();
        await h.Click(h.InSettings<Button>("StartOverButton"));
        Assert.False(h.InSettings<Button>("StartOverButton").IsVisible);
        Assert.False(h.InSettings<Button>("UndoButton").IsVisible);
        Assert.True(h.InSettings<ToggleButton>("Toggle").IsEnabled);
    }));

    [Fact]
    public Task Without_an_output_it_cannot_be_switched_on() => wpf.Run(() => LearningHost.Show(async h =>
    {
        h.Model.Select(null, "");
        await TestDialog.Idle();
        Assert.False(h.InSettings<ToggleButton>("Toggle").IsEnabled);
        Assert.Equal("Connect speakers or headphones to use this.", h.InSettings<TextBlock>("StateText").Text);
    }));

    [Theory]
    [MemberData(nameof(LearningCardTests.Sizes), MemberType = typeof(LearningCardTests))]
    public Task Every_row_fits(double width, double scaling) => wpf.Run(() => LearningHost.Show(async h =>
    {
        LearningChecks.Resize(h.Window, width, scaling);
        h.Model.Select(LearningHost.Output, "Headphones (Sony WH-1000XM5 Hands-Free AG Audio Stereo, connected through USB Bluetooth Adapter)");
        await h.Learn(Genre.RnB, bass: 2, mids: -2, treble: 2);
        h.Model.Answer(LearningScope.ThisGenre);
        await h.Learn(Genre.RnB, bass: -2, times: 12);
        await h.Learn(Genre.Classical, treble: 2);
        await h.Click(h.InSettings<Button>("ForgetAllButton"));
        LearningChecks.EverythingFits(h.Settings);
        await h.Click(h.InSettings<Button>("UndoButton"));
        Assert.Contains("learned from R&B / Soul · not in use, your latest edits say the opposite", h.RowTexts);
        LearningChecks.EverythingFits(h.Settings);
    }));
}

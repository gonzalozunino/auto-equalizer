using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Learning;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna.Learning;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>"Personalize Sound Assistant" in the real Settings.</summary>
[Collection(WpfCollection.Name)]
public class UsualSettingsTests(WpfThread wpf)
{
    private static readonly OutputDevice Headphones = new(Guid.NewGuid(), "JBL Tune 520BT", OutputStatus.Registered);

    private Task Show(Func<MainWindow, AutoEqController, string, Task> steps, string? saved = null) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-usual-settings-");
        try
        {
            var file = Path.Combine(folder.FullName, "usual-strengths.json");
            if (saved != null) File.WriteAllText(file, saved);
            var state = new AppState { Genre = Genre.Rock, ApoState = ApoState.Ready };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            controller.WatchingOutputForTesting = true;
            var window = new MainWindow(state, controller) { Width = 800, Height = 800, AllowClose = true, ShowInTaskbar = false };
            try
            {
                window.Show();
                await TestDialog.Idle();
                TestDialog.Invoke(window.SettingsButton);
                window.SettingsNav.SelectedIndex = 1;
                await TestDialog.Idle();
                controller.SelectOutputForTesting(Headphones); // Settings looks for the real one when it opens.
                await TestDialog.Idle();
                await steps(window, controller, file);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    private static void Learn(UsualStrengths usual, string words, Genre genre, int percent)
    {
        for (var i = 0; i < 3; i++) Assert.True(usual.Used(usual.Output, SoundAssistant.Suggest(words)!, genre, percent));
    }

    private static T[] InRows<T>(UsualSettings section, string name) where T : FrameworkElement =>
        [.. TestDialog.Descendants(section.Rows).OfType<T>().Where(part => part.Name == name)];

    private static string[] RowTexts(UsualSettings section) =>
        [.. TestDialog.Descendants(section.Rows).OfType<TextBlock>().Where(t => t.TextWrapping == TextWrapping.Wrap && t.Text.Length > 0).Select(t => t.Text)];

    [Fact]
    public Task Lists_scopes_forgets_and_undoes() => Show(async (window, controller, _) =>
    {
        var (section, usual) = (window.UsualSection, controller.Usual);
        Assert.True(section.IsVisible); // Also without My Sound.
        Assert.False(section.Toggle.IsChecked);
        Assert.False(section.Footer.IsVisible);
        section.Toggle.IsChecked = true;
        await TestDialog.Idle();
        Assert.True(usual.Enabled);
        Assert.Equal("Nothing learned yet on JBL Tune 520BT.", section.StateText.Text);

        Learn(usual, "more bass", Genre.Rock, 60);
        Learn(usual, "more treble", Genre.Pop, 35);
        await TestDialog.Idle();
        Assert.Equal(["More bass", "starts at 60% · from 3 choices in Rock", "More treble", "starts at 35% · from 3 choices in Pop"], RowTexts(section));
        Assert.Equal("On JBL Tune 520BT:", section.StateText.Text);

        InRows<RadioButton>(section, "AllOption")[0].Focus();
        InRows<RadioButton>(section, "AllOption")[0].IsChecked = true;
        await TestDialog.Idle();
        Assert.Equal(LearningScope.AllGenres, usual.Usual[0].Scope);
        Assert.Equal("More bass now starts at 60% in all genres.", section.NoticeText.Text);
        Assert.True(InRows<RadioButton>(section, "AllOption")[0] is { IsChecked: true, IsKeyboardFocused: true });
        TestDialog.Invoke(section.UndoButton);
        await TestDialog.Idle();
        Assert.True(InRows<RadioButton>(section, "OnlyOption")[0].IsChecked);

        TestDialog.Invoke(InRows<Button>(section, "ForgetButton")[1]);
        await TestDialog.Idle();
        Assert.Equal("Forgot more treble in Pop.", section.NoticeText.Text);
        TestDialog.Invoke(section.ForgetAllButton);
        await TestDialog.Idle();
        Assert.Empty(RowTexts(section));
        TestDialog.Invoke(section.UndoButton);
        await TestDialog.Idle();
        Assert.Equal(2, RowTexts(section).Length);

        controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Speakers", OutputStatus.Registered));
        await TestDialog.Idle();
        Assert.Equal("Nothing learned yet on Speakers.", section.StateText.Text);
        controller.SelectOutputForTesting(Headphones);
        section.Toggle.IsChecked = false;
        await TestDialog.Idle();
        Assert.Equal("Off. What it learned is kept but not used.", section.StateText.Text);
        Assert.False(section.Rows.IsVisible);
        Assert.True(section.ForgetAllButton.IsVisible);
        window.SettingsSearch.Text = "assistant strength";
        await TestDialog.Idle();
        Assert.True(section.IsVisible);
    });

    [Fact]
    public Task A_change_that_cannot_be_saved_leaves_the_option_as_it_was() => Show(async (window, controller, file) =>
    {
        var (section, usual) = (window.UsualSection, controller.Usual);
        usual.SetEnabled(true);
        Learn(usual, "more bass", Genre.Rock, 60);
        await TestDialog.Idle();
        File.Delete(file);
        Directory.CreateDirectory(file);
        InRows<RadioButton>(section, "AllOption")[0].IsChecked = true;
        await TestDialog.Idle();
        Assert.Equal("Couldn't save the change. Try again.", section.NoticeText.Text);
        Assert.True(InRows<RadioButton>(section, "OnlyOption")[0].IsChecked);
        section.Toggle.IsChecked = false;
        await TestDialog.Idle();
        Assert.True(section.Toggle.IsChecked);
    });

    [Fact]
    public Task Damaged_data_can_be_erased() => Show(async (window, controller, file) =>
    {
        var section = window.UsualSection;
        Assert.False(section.Toggle.IsEnabled);
        Assert.StartsWith("What was learned can’t be read", section.StateText.Text);
        Assert.Equal("damaged", File.ReadAllText(file));
        TestDialog.Invoke(section.StartOverButton);
        await TestDialog.Idle();
        Assert.True(section.Toggle.IsEnabled);
        Assert.False(section.StartOverButton.IsVisible);
        Assert.False(controller.Usual.Enabled);
    }, "damaged");
}

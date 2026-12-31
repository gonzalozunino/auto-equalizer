using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Listening;
using AutoEqualizer.Services;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>Comparing the changes in the preset editor, in the real window and with what is written for Equalizer APO.</summary>
[Collection(WpfCollection.Name)]
public class EditorCompareTests(WpfThread wpf)
{
    private static readonly double[] Evening = [4, 3, 1, 0, -1, 0, 2, 3, 3, 2];

    private sealed class Passage : IPassage
    {
        public TimeSpan Delay => TimeSpan.Zero;
        public bool Restart() => true;
        public void Next() { }
        public void Dispose() { }
    }

    private TimeSpan _now;
    private string _folder = "";

    private Task Run(Func<AppState, AutoEqController, MainWindow, Task> steps, double width = 800, double height = 800, bool music = true) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-editor-");
        _folder = folder.FullName;
        try
        {
            var state = new AppState { OnlineLookup = false, ApoState = ApoState.Ready };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), _folder)
            {
                WatchingOutputForTesting = true,
                IgnoresRealCallsForTesting = true,
                ClockForTesting = () => _now,
                PassageForTesting = _ => new Passage(),
            };
            controller.Apo.UseConfigDirForTesting(_folder);
            Output(controller, "Headphones (JBL TUNE520BT)");
            state.Customs.Add(new CustomPreset("Evening rock", Evening));
            var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false, Width = width, Height = height };
            try
            {
                window.Show();
                state.ApoState = ApoState.Ready;
                if (music) Play(controller, "Paper Lanterns", true);
                await TestDialog.Idle();
                await steps(state, controller, window);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    private static void Output(AutoEqController controller, string name) =>
        controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), name, OutputStatus.Registered));

    private static void Play(AutoEqController controller, string title, bool playing, string artist = "The Night Trams")
    {
        var track = new TrackInfo(title, artist, "");
        controller.OnMediaChangedForTesting(track, playing, "Spotify");
        controller.CompleteGenreLookup(track, new GenreResult(Genre.Rock, [new GenreTag("Rock")]));
    }

    private string Written => File.ReadAllText(Path.Combine(_folder, ApoConfig.PresetFileName));

    /// <summary>The bands that play. The comparison writes them at once and the live sound a moment later.</summary>
    private double[] Bands => [.. Regex.Matches(Regex.Match(Written, "^GraphicEQ:.*$", RegexOptions.Multiline).Value, @"[0-9.]+ (-?[0-9.]+)(?=;|\s*$)")
        .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))];

    private double Loudness => EqPreset.Create(Genre.Flat, Bands).LoudnessChange +
        double.Parse(Regex.Match(Written, "Preamp: (-?[0-9.]+)").Groups[1].Value, CultureInfo.InvariantCulture);

    private static async Task Click(Button button)
    {
        Assert.True(button is { IsVisible: true, IsEnabled: true }, button.Name);
        TestDialog.Invoke(button);
        await TestDialog.Idle();
    }

    private static async Task Edit(MainWindow window, string name = "Edit Evening rock")
    {
        Button? VisibleAction() => TestDialog.Descendants(window.BrowsePanel).OfType<Button>()
            .SingleOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == name);
        if (VisibleAction() == null) await Click(window.CatalogToggle);
        await Click(VisibleAction() ?? throw new InvalidOperationException(name));
    }

    private static Slider Band(MainWindow window, int i) => TestDialog.Descendants(window.SliderGrid).OfType<Slider>().ElementAt(i);

    private static async Task Move(MainWindow window, int band, double value)
    {
        Band(window, band).Value = value;
        await Task.Delay(150); // Ten changes a second at most.
        await TestDialog.Idle();
    }

    private async Task Wait(MainWindow window, double seconds)
    {
        _now += TimeSpan.FromSeconds(seconds);
        window.ComparingDraft!.Player.Tick();
        await TestDialog.Idle();
    }

    private static double[] With(double[] gains, int band, double value) => [.. gains.Select((gain, i) => i == band ? value : gain)];

    private Task Plays(double[] bands) => TestDialog.Until(() => Bands.SequenceEqual(bands), string.Join(" ", bands));

    [Fact]
    public Task Your_changes_and_the_saved_preset_at_the_same_loudness() => Run(async (state, _, window) =>
    {
        await Edit(window);
        Assert.False(window.CompareButton.IsEnabled);
        Assert.StartsWith("Move each band", window.EditorHint.Text);
        await Move(window, 0, 8);
        Assert.Contains("the saved preset", window.EditorHint.Text);
        await Click(window.CompareButton);

        var sides = window.DraftSides!;
        Assert.Equal(("Saved", "Your changes"), (sides.NameA.Text, sides.NameB.Text));
        Assert.Equal("Playing", sides.WordB.Text); // It starts with what the user did.
        Assert.True(sides.SideB.IsKeyboardFocused);
        Assert.False(sides.Votes.IsVisible);
        Assert.False(window.CompareButton.IsVisible);
        Assert.Contains("Preset editor", Written);
        Assert.Equal(With(Evening, 0, 8), Bands);
        var loudness = Loudness;
        await Wait(window, 4);
        Assert.Equal("Playing", sides.WordA.Text);
        Assert.Equal(Evening, Bands);
        Assert.Equal(loudness, Loudness, 0.15);
        Assert.Equal(With(Evening, 0, 8), state.Gains); // The curve stays on the edit.
        Assert.Equal(Evening[0], TestDialog.Descendants(window.SliderGrid).OfType<BandRail>().First().Mark);

        window.StopComparingLink.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
        await Plays(With(Evening, 0, 8)); // Live again.
        Assert.DoesNotContain("Preset editor", Written);
        Assert.True(window.CompareButton.IsKeyboardFocused);
        Assert.Null(TestDialog.Descendants(window.SliderGrid).OfType<BandRail>().First().Mark);
    });

    [Fact]
    public Task Moving_a_band_plays_your_changes_and_asks_to_listen_again() => Run(async (_, _, window) =>
    {
        await Edit(window);
        await Move(window, 0, 8);
        await Click(window.CompareButton);
        await Wait(window, 4);
        var player = window.ComparingDraft!.Player;
        Assert.True(player.Playing); // The saved one.
        await Move(window, 9, 6);
        Assert.False(player.Playing);
        Assert.True(player.Auto);
        Assert.Equal(With(With(Evening, 0, 8), 9, 6), Bands);
        Assert.Equal(TimeSpan.Zero, player.Heard(true));
        await Wait(window, 1);
        await Move(window, 9, 5); // The same moment of the song goes on.
        Assert.Equal(0.25, player.Progress, 0.01);
        Assert.Equal(5, Bands[9]);
    });

    [Fact]
    public Task Blind_mode_takes_one_vote_and_saves_it_nowhere() => Run(async (_, _, window) =>
    {
        await Edit(window);
        await Move(window, 0, 8);
        await Click(window.CompareButton);
        window.ComparingDraft!.ChangeIsAForTesting = () => true;
        var (sides, player) = (window.DraftSides!, window.ComparingDraft.Player);
        Assert.Equal(ControlAppearance.Primary, window.EditorSaveButton.Appearance);
        sides.BlindToggle.IsChecked = true;
        await TestDialog.Idle();
        Assert.Equal(("A", "B"), (sides.NameA.Text, sides.NameB.Text));
        Assert.Equal(ControlAppearance.Secondary, window.EditorSaveButton.Appearance);
        await Wait(window, 4);
        Assert.False(player.Playing); // B, the saved one.
        await Move(window, 9, 6);
        Assert.False(player.Playing); // Going to the other one would tell which is which.
        Assert.Equal(Evening, Bands);
        await Wait(window, 4);
        await Wait(window, 2.3);
        await Click(sides.BetterB);
        Assert.StartsWith("You picked the saved preset.", sides.ResultText.Text);
        Assert.Equal(("A · Your changes", "B · Saved"), (sides.NameA.Text, sides.NameB.Text));
        Assert.Equal(ControlAppearance.Secondary, window.EditorSaveButton.Appearance);
        await Plays(With(With(Evening, 0, 8), 9, 6));
        Assert.False(File.Exists(Path.Combine(_folder, "blind-tests.json")));

        await Move(window, 0, 6); // Other changes, another round.
        Assert.Equal(("A", "B"), (sides.NameA.Text, sides.NameB.Text));
        Assert.False(sides.Result.IsVisible);
        Assert.NotNull(player.Playing);
        await Wait(window, 4);
        await Wait(window, 2.3);
        await Click(sides.BetterA);
        Assert.Equal("You picked your changes.", sides.ResultText.Text);
        Assert.Equal(ControlAppearance.Primary, window.EditorSaveButton.Appearance);
    });

    [Fact]
    public Task Another_artist_with_the_same_title_is_another_song() => Run(async (_, controller, window) =>
    {
        await Edit(window);
        await Move(window, 0, 8);
        await Click(window.CompareButton);
        var sides = window.DraftSides!;
        sides.BlindToggle.IsChecked = true;
        await Wait(window, 4);
        await Wait(window, 2.3);
        Assert.True(sides.BetterA.IsEnabled);
        Play(controller, "Paper Lanterns", true, "Somebody Else");
        Assert.False(sides.BetterA.IsEnabled); // At once: the player isn't waiting for its next turn.
        await Wait(window, 0.8);
        Assert.False(sides.BetterA.IsEnabled);
        Assert.True(window.ComparingDraft!.Player.Heard(true) < TimeSpan.FromSeconds(1));
        Assert.True(window.ComparingDraft.Player.Heard(false) < TimeSpan.FromSeconds(1));
    });

    [Fact]
    public Task Without_changes_left_it_waits() => Run(async (_, _, window) =>
    {
        await Edit(window);
        await Move(window, 0, 8);
        await Click(window.CompareButton);
        await Move(window, 0, 4);
        Assert.True(window.CompareNothing.IsVisible);
        Assert.False(window.DraftSides!.IsVisible);
        Assert.Null(window.ComparingDraft!.Player.Playing);
        Assert.Equal(Evening, Bands);
        Assert.DoesNotContain("Preset editor", Written);
        await Move(window, 0, 7);
        Assert.False(window.CompareNothing.IsVisible);
        Assert.False(window.ComparingDraft.Player.Playing);
        Assert.Equal(With(Evening, 0, 7), Bands);
    });

    [Fact]
    public Task Saving_and_cancelling_leave_what_they_should() => Run(async (state, _, window) =>
    {
        var before = DefaultPresets.For(Genre.Rock).Gains.ToArray();
        await Edit(window);
        await Move(window, 0, 8);
        await Click(window.CompareButton);
        await Wait(window, 4);
        await Click(window.EditorActions.Children.OfType<Button>().Single(b => Equals(b.Content, "Cancel")));
        Assert.Null(window.ComparingDraft);
        await Plays(before);
        Assert.Equal(Evening, state.Customs.Single(c => c.Name == "Evening rock").Gains);

        await Edit(window);
        await Move(window, 0, 8);
        await Click(window.CompareButton);
        await Wait(window, 4);
        Assert.Equal(Evening, Bands);
        await Click(window.EditorSaveButton);
        Assert.Null(window.ComparingDraft);
        Assert.Equal(8, state.Customs.Single(c => c.Name == "Evening rock").Gains[0]);
        await Plays(With(Evening, 0, 8));
        Assert.DoesNotContain("Preset editor", Written);
    });

    [Fact]
    public Task A_new_preset_and_a_genre_use_it_too() => Run(async (state, _, window) =>
    {
        await Edit(window, "New preset");
        await Move(window, 0, 9);
        Assert.Contains("the sound you had", window.EditorHint.Text);
        await Click(window.CompareButton);
        Assert.Equal("Before", window.DraftSides!.NameA.Text);
        await Wait(window, 4);
        Assert.Equal(DefaultPresets.For(Genre.Rock).Gains, Bands);
        await Click(window.EditorActions.Children.OfType<Button>().Single(b => Equals(b.Content, "Cancel")));

        await Edit(window, "Edit Jazz");
        await Move(window, 0, 9);
        await Click(window.CompareButton);
        Assert.Equal("Saved", window.DraftSides!.NameA.Text);
        await Wait(window, 4);
        Assert.Equal(DefaultPresets.For(Genre.Jazz).Gains, Bands);
        await Click(window.EditorResetButton);
        await Task.Delay(150);
        Assert.True(window.CompareNothing.IsVisible);
    });

    [Fact]
    public Task Another_output_a_call_or_hiding_the_window_ends_it() => Run(async (state, controller, window) =>
    {
        await Edit(window);
        await Move(window, 0, 8);
        await Click(window.CompareButton);
        await Wait(window, 4);
        Output(controller, "Speakers");
        await TestDialog.Idle();
        Assert.Null(window.ComparingDraft);
        await Plays(With(Evening, 0, 8));

        await Click(window.CompareButton);
        await Wait(window, 4);
        window.Hide();
        Assert.Null(window.ComparingDraft);
        await Plays(With(Evening, 0, 8));
        window.Show();
        await TestDialog.Idle();

        await Click(window.CompareButton);
        state.PauseForCalls = true;
        var call = new AudioContext(AudioContextKind.Call, "Call", "Google Chrome is using your microphone");
        controller.UpdateCallContext(call, TimeSpan.Zero);
        controller.UpdateCallContext(call, TimeSpan.FromSeconds(5));
        await TestDialog.Idle();
        Assert.True(state.InCall);
        Assert.Null(window.ComparingDraft);
        Assert.False(window.CompareButton.IsEnabled);
        Assert.All(Bands, gain => Assert.Equal(0, gain));
    });

    [Fact]
    public Task In_silence_it_waits_for_the_user() => Run(async (_, _, window) =>
    {
        await Edit(window);
        await Move(window, 0, 8);
        await Click(window.CompareButton);
        Assert.Null(window.ComparingDraft!.Player.Playing);
        Assert.StartsWith("No music is playing.", window.DraftSides!.Tip.Text);
        await Click(window.DraftSides.SideA);
        Assert.Equal(Evening, Bands);
    }, music: false);

    [Theory]
    [InlineData(800, 800)]
    [InlineData(680, 640)]
    [InlineData(1366, 728)]
    [InlineData(800, 1000)]
    public Task Everything_fits_or_can_be_scrolled_to(double width, double height) => Run(async (_, _, window) =>
    {
        void Fits(string step)
        {
            window.UpdateLayout();
            var panel = window.EditorPanel.TransformToAncestor(window.Body).TransformBounds(new Rect(window.EditorPanel.RenderSize));
            var status = window.StatusLine.TransformToAncestor(window.Body).TransformBounds(new Rect(window.StatusLine.RenderSize));
            Assert.True(panel.Bottom <= status.Top + 1, $"{step}: the editor ends at {panel.Bottom} and the status line starts at {status.Top}.");
            Assert.True(status.Bottom <= window.Body.ActualHeight + 1, $"{step}: the status line is cut.");
            // Only a short window with one column has to scroll. On a small screen, 1366 wide becomes that too.
            var isShort = window.SideColumn.Width.Value == 0 && window.ActualHeight < 750;
            Assert.True(isShort || window.EditorScroll.ScrollableHeight < 1, $"{step}: {window.EditorScroll.ScrollableHeight} are out of view.");
        }

        Assert.True(window.HeadphoneBanner.IsVisible);
        await Edit(window);
        Assert.False(window.HeadphoneBanner.IsVisible); // It would open another comparison.
        Assert.Equal(0, window.EditorScroll.ScrollableHeight); // The button is in view, even in the smallest window.
        Fits("editing");
        var track = window.SliderScale.ActualHeight;
        await Move(window, 0, 8);
        Fits("changed");
        await Click(window.CompareButton);
        await TestDialog.Idle();
        Fits("comparing");
        Assert.True(window.SliderScale.ActualHeight >= 110);
        window.DraftSides!.BlindToggle.IsChecked = true;
        await TestDialog.Idle();
        await TestDialog.Idle();
        Fits("blind");
        var votes = window.DraftSides.Votes;
        var bottom = votes.TransformToAncestor(window.EditorScroll).Transform(new Point(0, votes.ActualHeight)).Y;
        Assert.InRange(bottom, 0, window.EditorScroll.ActualHeight + 1); // It scrolls to them by itself.
        window.StopComparingLink.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
        await TestDialog.Idle();
        Fits("after");
        Assert.Equal(track, window.SliderScale.ActualHeight, 25.0);
        await Click(window.EditorActions.Children.OfType<Button>().Single(b => Equals(b.Content, "Cancel")));
        Assert.True(window.EqCard.IsVisible);
        Assert.True(window.HeadphoneBanner.IsVisible);
    }, width, height);
}

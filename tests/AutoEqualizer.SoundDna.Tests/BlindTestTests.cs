using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using AutoEqualizer.Blind;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Headphones;
using AutoEqualizer.Services;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>The blind test, from the offer of a song to easing by itself, and with headphones.</summary>
[Collection(WpfCollection.Name)]
public class BlindTestTests(WpfThread wpf)
{
    private static readonly OutputDevice Jbl = new(Guid.NewGuid(), "Headphones (JBL TUNE520BT)", OutputStatus.Registered);
    private static readonly OutputDevice Speakers = new(Guid.NewGuid(), "Speakers (Realtek(R) Audio)", OutputStatus.Registered);
    // The deep bass is over what most rock songs have.
    private static readonly SongReading Bassy = new([5.5, 5, 3, 0.8, -0.2, -1.2, -3.6, -3.4, 0.4, 1.4], [5.3, 3.4, 0.3, -1, -3.5, 0.9], 8.4, null, 61);

    private sealed class Ear : IDisposable { public void Dispose() { } }

    private Action<SongMonitor.Report>? _hear;
    private string _folder = "";
    private string TestsFile => Path.Combine(_folder, "blind-tests.json");

    private Task Run(Func<AppState, AutoEqController, MainWindow, Task> steps, OutputDevice? output = null, Action? before = null) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-blind-");
        _folder = folder.FullName;
        try
        {
            before?.Invoke();
            var state = new AppState { OnlineLookup = false, ApoState = ApoState.Ready, ListenToSongs = true };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), _folder)
            {
                WatchingOutputForTesting = true,
                IgnoresRealCallsForTesting = true,
                EarForTesting = (_, _, report, _) =>
                {
                    _hear = report;
                    return new Ear();
                },
            };
            controller.Apo.UseConfigDirForTesting(_folder);
            controller.SelectOutputForTesting(output ?? Speakers);
            var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false, Width = 800, Height = 800 };
            try
            {
                window.Show();
                state.ApoState = ApoState.Ready;
                await TestDialog.Idle();
                await steps(state, controller, window);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    /// <summary>A song plays and its genre is found. With a reading, it was also heard for a minute.</summary>
    private async Task Play(AutoEqController controller, string title, SongReading? heard = null)
    {
        var track = new TrackInfo(title, "The Night Trams", "");
        controller.OnMediaChangedForTesting(track, true, "Spotify");
        controller.CompleteGenreLookup(track, new GenreResult(Genre.Rock, [new GenreTag("Rock")]));
        if (heard is not null) _hear!(new SongMonitor.Report(heard.Seconds, heard, 0));
        await TestDialog.Idle();
    }

    private string Written => File.ReadAllText(Path.Combine(_folder, ApoConfig.PresetFileName));
    private double Preamp => double.Parse(Regex.Match(Written, "Preamp: (-?[0-9.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    private int Filters => Regex.Count(Written, "^Filter:", RegexOptions.Multiline);

    private static double[] Heard(AutoEqController controller) => controller.Layers()[^1].After.ToArray();

    /// <summary>A finished or half-done test from another day.</summary>
    private void Saved(int won, int other)
    {
        var tests = new Core.Listening.BlindTests(TestsFile);
        for (var i = 0; i < won + other; i++) tests.Add(Core.Listening.BlindTests.Easing, i < won ? BlindAnswer.Change : BlindAnswer.CantTell);
    }

    private static async Task Click(Button button)
    {
        Assert.True(button is { IsVisible: true, IsEnabled: true }, button.Name);
        TestDialog.Invoke(button);
        await TestDialog.Idle();
    }

    /// <summary>Opens a dialog as the user does, runs the steps and closes it.</summary>
    private static async Task Open<T>(Window owner, Action open, Func<T, Task> steps) where T : Window
    {
        Task? running = null;
        _ = owner.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var dialog = owner.OwnedWindows.OfType<T>().Single();
            running = Drive();

            async Task Drive()
            {
                try
                {
                    await TestDialog.Until(() => dialog.IsLoaded, "the window");
                    await TestDialog.Idle();
                    await steps(dialog);
                }
                finally
                {
                    if (dialog.IsVisible) dialog.Close();
                }
            }
        });
        open(); // Until it closes.
        await TestDialog.Until(() => running is not null, "the steps");
        await running!;
        await TestDialog.Idle();
    }

    private static void Follow(Hyperlink link) => link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));

    private static Task OpenTest(MainWindow window, Func<BlindTestWindow, Task> steps) => Open(window, () => TestDialog.Invoke(window.EasingTestButton), steps);

    private static async Task Settings(MainWindow window)
    {
        window.ShowSettings(refreshOutput: false); // This PC's own output would take the place of the test's.
        await TestDialog.Idle();
    }

    [Fact]
    public Task A_round_plays_both_at_the_same_loudness_and_hides_the_pick() => Run(async (state, controller, window) =>
    {
        await Play(controller, "Paper Lanterns", Bassy);
        TestDialog.Invoke(window.EarChip);
        await TestDialog.Idle();
        var song = window.WhyPanel.Song;
        Assert.True(song.BlindLine.IsVisible);
        Assert.False(song.Automatic.IsVisible);
        var preset = Heard(controller);
        var before = Preamp;

        await Open<BlindTestWindow>(window, () => Follow(song.BlindLink), async dialog =>
        {
            dialog.ChangeIsAForTesting = () => throw new InvalidOperationException("The round had already started.");
            Assert.True(dialog.RoundPanel.IsVisible);
            Assert.Equal("Song 1 of 20", dialog.Counter.Text);
            Assert.False(dialog.BetterA.IsEnabled);
            await Click(dialog.SideA);
            var a = (Written, Preamp);
            Assert.Equal("Playing", dialog.WordA.Text);
            Assert.False(dialog.Same.IsEnabled); // Both first.
            await Click(dialog.SideB);
            var b = (Written, Preamp);
            Assert.NotEqual(a.Written, b.Written);
            Assert.Contains("Blind test", a.Written);
            Assert.Contains("Blind test", b.Written);
            Assert.True(Math.Max(a.Preamp, b.Preamp) <= before + 0.05, "No side plays louder than the song did.");
            Assert.Equal("Listen again", dialog.WordA.Text);
            await Click(dialog.SideA);
            Assert.Equal(a.Written, Written);

            await Click(dialog.BetterA);
            Assert.Equal("Saved, 1 of 20", dialog.WaitTitle.Text);
            Assert.StartsWith("What you picked stays on", dialog.WaitText.Text);
            Assert.DoesNotContain("Blind test", Written);
        });

        Assert.Equal(1, state.EasingTest.Done);
        Assert.True(state.Fit.Blind);
        Assert.Equal("Your blind pick is on for this song", song.FitTitle.Text);
        Assert.Equal("Deep bass · Blind pick", state.SongLabel);
        Assert.Equal(preset, Heard(controller)); // Nothing on screen tells.
        TestDialog.Invoke(window.WhyPanel.DoneButton);
        await TestDialog.Idle();
        Assert.False(window.EaseLegend.IsVisible);
        Assert.Equal(state.Gains, state.SessionGains);

        // Unless the user asks to change it.
        controller.AnswerOffer(null);
        Assert.Equal(FitKind.Offer, state.Fit.Kind);
        controller.AnswerOffer(EaseChoice.Ease);
        Assert.False(state.Fit.Blind);
        Assert.NotEqual(preset, Heard(controller));
    });

    [Fact]
    public Task Each_song_has_one_round_and_the_last_one_tells_the_result() => Run(async (state, controller, window) =>
    {
        await Play(controller, "One", Bassy);
        await Play(controller, "Two", Bassy);
        await Settings(window);
        Assert.Equal("Continue test", window.EasingTestButton.Content);
        Assert.False(window.EaseAutomaticallyToggle.IsVisible);

        await OpenTest(window, async dialog =>
        {
            var changeIsA = false;
            async Task Round()
            {
                // The eased side is the one with less deep bass.
                await Click(dialog.SideA);
                var a = Bands();
                await Click(dialog.SideB);
                changeIsA = a[0] < Bands()[0];
                await Click(changeIsA ? dialog.BetterA : dialog.BetterB);
            }

            Assert.Equal("Song 19 of 20", dialog.Counter.Text);
            await Round();
            Assert.True(dialog.WaitPanel.IsVisible);
            Assert.Equal("One", ((dialog.Songs.Children.OfType<Border>().Single().Child as DockPanel)!.Children[1] as TextBlock)!.Text);

            await Play(controller, "Two", Bassy); // It had its round.
            Assert.True(dialog.WaitPanel.IsVisible);
            Assert.Equal("Saved, 19 of 20", dialog.WaitTitle.Text);
            await Play(controller, "Flat song", Bassy with { Zones = [0, 0, 0, 0, 0, 0] });
            Assert.True(dialog.WaitPanel.IsVisible); // Nothing to ease.
            Assert.Equal("19 of 20 songs done", dialog.WaitTitle.Text); // The pick was for the other song.
            await Play(controller, "One");
            Assert.True(dialog.RoundPanel.IsVisible);
            await Click(dialog.SideA);
            await Play(controller, "Flat song"); // The song ended before the answer.
            Assert.True(dialog.WaitPanel.IsVisible);
            Assert.DoesNotContain("Blind test", Written);
            await Play(controller, "One");
            Assert.False(dialog.Same.IsEnabled); // It starts over.
            await Round();

            Assert.True(dialog.ResultPanel.IsVisible);
            Assert.Equal("The eased sound won 16 of 20", dialog.ResultTitle.Text);
            Assert.Equal("Guessing gets 16 or more only about 1 time in 170.", dialog.Odds.Text);
            Assert.Equal(20, dialog.Marks.Children.Count);
            Assert.False(state.EaseAutomatically); // Only if the user says so.
            await Click(dialog.FirstButton);
            Assert.False(dialog.IsVisible);
        });

        Assert.True(state is { EaseAutomatically: true, CanEaseAutomatically: true });
        Assert.True(window.EaseAutomaticallyToggle.IsVisible);
        Assert.False(state.Fit.Blind); // Now it can be told.
        Assert.Equal(FitKind.Eased, state.Fit.Kind);
        Assert.False(state.Fit.Auto); // The user picked this one.
    }, before: () => Saved(14, 4));

    private double[] Bands()
    {
        var gains = Regex.Match(Written, @"GraphicEQ: (.*)").Groups[1].Value;
        return [.. gains.Split(';').Select(p => double.Parse(p.Trim().Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture))];
    }

    [Fact]
    public Task Eases_by_itself_and_can_be_undone() => Run(async (state, controller, window) =>
    {
        Assert.True(state.CanEaseAutomatically);
        await Play(controller, "Paper Lanterns", Bassy);
        Assert.Equal(FitKind.Offer, state.Fit.Kind); // It's possible, but nobody turned it on.
        var preset = Heard(controller);
        TestDialog.Invoke(window.EarChip);
        await TestDialog.Idle();
        var song = window.WhyPanel.Song;
        Assert.True(song.Automatic.IsVisible);
        Assert.False(song.BlindLine.IsVisible);
        song.AutomaticToggle.IsChecked = true;
        await TestDialog.Idle();
        Assert.True(state.EaseAutomatically);
        Assert.StartsWith("Eased automatically: ", song.FitTitle.Text);
        Assert.Equal("Deep bass · Eased automatically", state.SongLabel);
        Assert.True(Heard(controller)[0] < preset[0]);
        _hear!(new SongMonitor.Report(130, Bassy with { Seconds = 130, Zones = [0, 0, 0, 0, 0, 0] }, 0));
        await TestDialog.Idle();
        Assert.True(state.Fit.Auto); // It doesn't come and go in the same song.

        await Click(song.UndoButton);
        Assert.Equal(FitKind.Kept, state.Fit.Kind);
        Assert.Equal(preset, Heard(controller));
        await Play(controller, "Another", Bassy);
        Assert.True(state.Fit.Auto);
        await Play(controller, "Paper Lanterns");
        Assert.Equal(FitKind.Kept, state.Fit.Kind); // Also the next time.

        state.SuggestEasing = false; // It's about questions, not this.
        await Play(controller, "Another");
        Assert.True(state.Fit.Auto);
        state.EaseAutomatically = false;
        Assert.Null(state.Easing);
    }, before: () => Saved(16, 4));

    [Fact]
    public Task Losing_a_new_test_turns_it_off() => Run(async (state, controller, window) =>
    {
        state.EaseAutomatically = true;
        await Settings(window);
        Assert.Equal("See result", window.EasingTestButton.Content);
        await OpenTest(window, async dialog =>
        {
            Assert.Equal("Done", dialog.FirstButton.Content); // It's already automatic.
            await Click(dialog.SecondButton);
            Assert.Equal("Play a song to start", dialog.WaitTitle.Text);
            Assert.True(state is { EaseAutomatically: true, CanEaseAutomatically: true }); // Until the new one ends.
            for (var i = 0; i < BlindTest.Rounds; i++)
            {
                await Play(controller, $"Song {i}", Bassy);
                await Click(dialog.SideA);
                await Click(dialog.SideB);
                await Click(dialog.Same);
            }
            Assert.Equal("No clear winner: 0 of 20", dialog.ResultTitle.Text);
        });
        Assert.False(state.EaseAutomatically);
        Assert.False(state.CanEaseAutomatically);
        Assert.False(window.EaseAutomaticallyToggle.IsVisible);
        Assert.Equal(FitKind.Kept, state.Fit.Kind);
    }, before: () => Saved(20, 0));

    [Fact]
    public Task Says_why_it_waits() => Run(async (state, controller, window) =>
    {
        await Play(controller, "Paper Lanterns", Bassy);
        await Settings(window);
        state.SuggestEasing = false; // The test asks anyway.
        await OpenTest(window, async dialog =>
        {
            Assert.True(dialog.RoundPanel.IsVisible);
            controller.OnMediaChangedForTesting(new TrackInfo("Paper Lanterns", "The Night Trams", ""), false, "Spotify");
            await TestDialog.Idle();
            Assert.False(dialog.SideA.IsEnabled);
            Assert.StartsWith("The music is paused", dialog.Tip.Text);
            controller.PickGenre(Genre.Jazz);
            await TestDialog.Idle();
            Assert.StartsWith("Auto by genre is off", dialog.WaitText.Text);
            state.ListenToSongs = false;
            await TestDialog.Idle();
            Assert.StartsWith("Turn on Listen to your music", dialog.WaitText.Text);
        });
        Assert.False(window.EasingTestButton.IsEnabled);
        Assert.Equal(FitKind.None, state.Fit.Kind);
    });

    [Fact]
    public Task Says_when_an_answer_cant_be_saved() => Run(async (state, controller, window) =>
    {
        await Play(controller, "Paper Lanterns", Bassy);
        await Settings(window);
        await OpenTest(window, async dialog =>
        {
            await Click(dialog.SideA);
            await Click(dialog.SideB);
            Directory.CreateDirectory(TestsFile); // Something is in the way.
            await Click(dialog.BetterA);
            Assert.StartsWith("Couldn’t save", dialog.Tip.Text);
            Assert.True(dialog.RoundPanel.IsVisible);
            Directory.Delete(TestsFile);
            await Click(dialog.BetterA);
            Assert.Equal(1, state.EasingTest.Done);
        });
    });

    [Fact]
    public Task Tests_the_headphones_with_any_song() => Run(async (state, controller, window) =>
    {
        await Open<HeadphonesWindow>(window, () => TestDialog.Invoke(window.HeadphonesHear), async headphones =>
        {
            Assert.Equal("", headphones.BlindDone.Text);
            await Open<BlindTestWindow>(headphones, () => Follow(headphones.BlindLink), async dialog =>
            {
                for (var i = 1; i <= 2; i++)
                {
                    Assert.Equal($"Round {i} of 20", dialog.Counter.Text);
                    await Click(dialog.SideA);
                    var a = Filters;
                    await Click(dialog.SideB);
                    Assert.NotEqual(a > 0, Filters > 0);
                    await Click(dialog.Same);
                    Assert.False(dialog.Same.IsEnabled);
                }
            });
            Assert.Equal(", 2 of 20 rounds done", headphones.BlindDone.Text);
            Assert.True(Filters > 0); // Back to the corrected sound.
            headphones.Amount.Value = 50; // Another sound, another test.
            Assert.Equal("", headphones.BlindDone.Text);
        });
        Assert.Equal(0, state.EasingTest.Done);
        Assert.Equal(0, Filters);
    }, Jbl);

    [Fact]
    public Task Closes_both_windows_when_the_output_changes() => Run(async (state, controller, window) =>
    {
        await Open<HeadphonesWindow>(window, () => TestDialog.Invoke(window.HeadphonesHear), async headphones =>
            await Open<BlindTestWindow>(headphones, () => Follow(headphones.BlindLink), async dialog =>
            {
                await Click(dialog.SideA);
                controller.SelectOutputForTesting(Speakers);
                await TestDialog.Idle();
                Assert.False(dialog.IsVisible);
                Assert.False(headphones.IsVisible);
            }));
        Assert.Equal(0, Filters);
        Assert.DoesNotContain("Blind test", Written);
    }, Jbl);
}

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
using AutoEqualizer.Listening;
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

    private sealed class Ear(Action stop) : IDisposable { public void Dispose() => stop(); }

    private sealed class Passage : IPassage
    {
        public TimeSpan Delay => TimeSpan.FromMilliseconds(200);
        public bool Restart() => true;
        public void Next() { }
        public void Dispose() { }
    }

    private TimeSpan _now;
    private readonly List<bool> _opened = [];
    private bool _listening;
    private Action<SongMonitor.Report>? _hear;
    private SongListener? _listener;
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
                EarForTesting = (_, listener, report, _) =>
                {
                    (_hear, _listener) = (report, listener);
                    _listening = true;
                    return new Ear(() => _listening = false);
                },
                ClockForTesting = () => _now,
                PassageForTesting = music =>
                {
                    _opened.Add(music);
                    return new Passage();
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
    private async Task Play(AutoEqController controller, string title, SongReading? heard = null, string artist = "The Night Trams", Genre genre = Genre.Rock)
    {
        var track = new TrackInfo(title, artist, "");
        controller.OnMediaChangedForTesting(track, true, "Spotify");
        controller.CompleteGenreLookup(track, new GenreResult(genre, [new GenreTag(genre.ToString())]));
        if (heard is not null && _listening) _hear!(new SongMonitor.Report(heard.Seconds, heard, 0));
        await TestDialog.Idle();
    }

    private string Written => File.ReadAllText(Path.Combine(_folder, ApoConfig.PresetFileName));
    private double Preamp => double.Parse(Regex.Match(Written, "Preamp: (-?[0-9.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    private int Filters => Regex.Count(Written, "^Filter:", RegexOptions.Multiline);

    private static double[] Heard(AutoEqController controller) => controller.Layers()[^1].After.ToArray();

    /// <summary>A finished or half-done test from another day. C is the change and - "Can't tell".</summary>
    private void Saved(string votes)
    {
        var tests = new Core.Listening.BlindTests(TestsFile);
        foreach (var vote in votes) tests.Add(Core.Listening.BlindTests.Easing, vote == 'C' ? BlindAnswer.Change : BlindAnswer.CantTell);
    }

    /// <summary>Time goes by with the window open.</summary>
    private async Task Wait(BlindTestWindow dialog, double seconds)
    {
        _now += TimeSpan.FromSeconds(seconds);
        dialog.Player.Tick();
        await TestDialog.Idle();
    }

    /// <summary>Listens to A and then to B, enough to answer.</summary>
    private async Task Hear(BlindTestWindow dialog, Action? atA = null, Action? atB = null)
    {
        await Click(dialog.Sides.SideA);
        await Wait(dialog, 2.3);
        atA?.Invoke();
        await Click(dialog.Sides.SideB);
        await Wait(dialog, 2.3);
        atB?.Invoke();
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
            Assert.Equal("Song 1 · We’ll stop when your preference is clear.", dialog.Counter.Text);
            Assert.Equal(6, dialog.Dots.Children.Count);
            Assert.Equal([true], _opened);
            Assert.False(_listening); // The same four seconds aren't the song.
            Assert.Equal("Playing", dialog.Sides.WordA.Text); // It starts by itself.
            await Wait(dialog, 3);
            var a = (Written, Preamp);
            Assert.False(dialog.Sides.Same.IsEnabled); // Both first.
            await Wait(dialog, 1.3);
            Assert.Equal("Playing", dialog.Sides.WordB.Text); // And changes by itself.
            var b = (Written, Preamp);
            await Wait(dialog, 2);
            Assert.False(dialog.Sides.Same.IsEnabled);
            await Wait(dialog, 0.3);
            Assert.True(dialog.Sides.Same.IsEnabled);
            Assert.NotEqual(a.Written, b.Written);
            Assert.Contains("Blind test", a.Written);
            Assert.Contains("Blind test", b.Written);
            Assert.True(Math.Max(a.Preamp, b.Preamp) <= before + 0.05, "No side plays louder than the song did.");
            Assert.Equal("Listen again", dialog.Sides.WordA.Text);
            await Click(dialog.Sides.SideA);
            Assert.Equal(a.Written, Written);
            Assert.False(dialog.Sides.AutoToggle.IsChecked); // The user took over.
            await Wait(dialog, 5);
            Assert.Equal("Playing", dialog.Sides.WordA.Text);
            dialog.Sides.SampleToggle.IsChecked = false;
            await TestDialog.Idle();
            Assert.Equal("Matched loudness", dialog.About.Text);

            await Click(dialog.Sides.BetterA);
            Assert.Equal("Saved", dialog.WaitTitle.Text);
            Assert.StartsWith("1 song done", dialog.WaitCounter.Text);
            Assert.StartsWith("What you picked stays on", dialog.WaitText.Text);
            Assert.DoesNotContain("Blind test", Written);
            Assert.True(_listening);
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
                double a = 0, b = 0;
                await Hear(dialog, () => a = Bands()[0], () => b = Bands()[0]);
                changeIsA = a < b;
                await Click(changeIsA ? dialog.Sides.BetterA : dialog.Sides.BetterB);
            }

            Assert.StartsWith("Song 9 ·", dialog.Counter.Text);
            Assert.Equal(10, dialog.Dots.Children.Count);
            await Round();
            Assert.True(dialog.WaitPanel.IsVisible);
            Assert.Equal("One", ((dialog.Songs.Children.OfType<Border>().Single().Child as DockPanel)!.Children[1] as TextBlock)!.Text);

            await Play(controller, "Two", Bassy); // It had its round.
            Assert.True(dialog.WaitPanel.IsVisible);
            Assert.Equal("Saved", dialog.WaitTitle.Text);
            await Play(controller, "Flat song", Bassy with { Zones = [0, 0, 0, 0, 0, 0] });
            Assert.True(dialog.WaitPanel.IsVisible); // Nothing to ease.
            Assert.Equal("Play another song to go on", dialog.WaitTitle.Text); // The pick was for the other song.
            await Play(controller, "One");
            Assert.True(dialog.RoundPanel.IsVisible);
            Assert.Equal("Listen", dialog.Sides.WordA.Text); // Nobody asked to hear this song over and over.
            await Click(dialog.Sides.SideA);
            await Play(controller, "Flat song"); // The song ended before the answer.
            Assert.True(dialog.WaitPanel.IsVisible);
            Assert.DoesNotContain("Blind test", Written);
            await Play(controller, "One");
            Assert.False(dialog.Sides.Same.IsEnabled); // It starts over.
            await Round();

            Assert.True(dialog.ResultPanel.IsVisible);
            Assert.Equal("You prefer the eased sound", dialog.ResultTitle.Text);
            Assert.Equal("You picked the eased sound on 9 of 10 songs. Guessing gets a result like this about 1 time in 47.", dialog.Odds.Text);
            Assert.False(state.EaseAutomatically); // Only if the user says so.
            await Click(dialog.FirstButton);
            Assert.False(dialog.IsVisible);
        });

        Assert.True(state is { EaseAutomatically: true, CanEaseAutomatically: true });
        Assert.True(window.EaseAutomaticallyToggle.IsVisible);
        Assert.False(state.Fit.Blind); // Now it can be told.
        Assert.Equal(FitKind.Eased, state.Fit.Kind);
        Assert.False(state.Fit.Auto); // The user picked this one.
    }, before: () => Saved("CC-CCCCC"));

    /// <summary>Plays a song and returns what is written for it once nothing moves.</summary>
    private async Task<string> Usual(AppState state, AutoEqController controller)
    {
        state.SmoothTransitions = false;
        await Play(controller, "Paper Lanterns", Bassy);
        await TestDialog.Until(() => Written.Contains("Preset: Rock"), "the preset");
        await Task.Delay(300);
        await TestDialog.Idle();
        return Written;
    }

    [Fact]
    public Task Spotify_on_another_device_stops_the_round_and_brings_the_usual_sound_back() => Run(async (state, controller, window) =>
    {
        var (place, asked) = (PlaybackPlace.Here, 0);
        controller.FindPlaybackForTesting = (_, player) =>
        {
            Assert.Equal("Spotify", player);
            Interlocked.Increment(ref asked);
            return place;
        };
        async Task Move(BlindTestWindow dialog, PlaybackPlace to)
        {
            place = to;
            controller.CheckPlaceNow();
            await Wait(dialog, 0.8);
        }
        var usual = await Usual(state, controller);
        Assert.Equal(0, asked); // Nothing is compared.
        await Settings(window);
        await OpenTest(window, async dialog =>
        {
            Assert.True(asked > 0);
            Assert.NotEqual(usual, Written);
            await Wait(dialog, 4.2);
            await Wait(dialog, 2.3);
            Assert.True(dialog.Sides.Same.IsEnabled);

            await Move(dialog, PlaybackPlace.Elsewhere); // Windows still says that it's playing.
            Assert.True(state is { IsPlaying: true, MusicSource: null, MusicElsewhere: true });
            Assert.True(dialog.RoundPanel.IsVisible);
            Assert.False(dialog.Sides.Same.IsEnabled);
            Assert.False(dialog.Sides.SideA.IsEnabled);
            Assert.Contains("another device", dialog.Sides.Tip.Text);
            Assert.Equal(usual, Written);
            var opened = _opened.Count;
            for (var i = 0; i < 4; i++) await Wait(dialog, 4.2);
            Assert.Equal((opened, usual), (_opened.Count, Written));

            await Move(dialog, PlaybackPlace.Here); // The same song.
            Assert.NotEqual(usual, Written);
            Assert.False(dialog.Sides.Same.IsEnabled);
            for (var i = 0; i < 3; i++) await Wait(dialog, 4.2);
            Assert.Equal(opened + 1, _opened.Count);
            Assert.True(dialog.Sides.Same.IsEnabled);

            await Move(dialog, PlaybackPlace.Unknown); // An app that can't be told apart works as always.
            Assert.True(dialog.Sides.Same.IsEnabled);
            place = PlaybackPlace.Elsewhere; // Nobody asks for it, and it's found out.
            await TestDialog.Until(() => state.MusicElsewhere, "the check");
        });
        Assert.False(state.MusicElsewhere); // Only while something is compared.
        Assert.NotNull(state.MusicSource);
        Assert.Equal(0, state.EasingTest.Done);
        Assert.Equal(usual, Written);
    });

    [Fact]
    public Task My_Sound_gives_the_usual_sound_back_while_the_music_is_elsewhere() => Run(async (state, controller, window) =>
    {
        var place = PlaybackPlace.Here;
        controller.FindPlaybackForTesting = (_, _) => place;
        var usual = await Usual(state, controller);
        controller.RunCalibration(session =>
        {
            var pair = new Core.Personalization.PreferenceSession(1).NextPair();
            using var player = controller.Compare(needsMusic: true);
            void Move(PlaybackPlace to)
            {
                place = to;
                controller.CheckPlaceNow();
                player.MusicChanged();
                _now += TimeSpan.FromSeconds(0.8);
                player.Tick();
            }
            player.Start(a => a ? session.Audition(pair.A, pair.B) : session.Audition(pair.B, pair.A));
            player.Listen(true);
            Assert.Contains("My Sound", Written);
            Move(PlaybackPlace.Elsewhere);
            Assert.True(player.Paused);
            Assert.Equal(usual, Written);
            Move(PlaybackPlace.Here);
            Assert.True(player.Playing);
            Assert.Contains("My Sound", Written);

            // With the app's own sample it doesn't matter where the music is.
            using var sample = controller.Compare(needsMusic: true, sample: true);
            Move(PlaybackPlace.Elsewhere);
            Assert.False(sample.IsElsewhere);
        });
        Assert.Equal(usual, Written);
    });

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
    }, before: () => Saved("CCCCCC"));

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
            for (var i = 0; i < BlindRules.Alike; i++)
            {
                await Play(controller, $"Song {i}", Bassy);
                await Hear(dialog);
                await Click(dialog.Sides.Same);
            }
            Assert.Equal("You can’t hear a clear difference", dialog.ResultTitle.Text);
        });
        Assert.False(state.EaseAutomatically);
        Assert.False(state.CanEaseAutomatically);
        Assert.False(window.EaseAutomaticallyToggle.IsVisible);
        Assert.Equal(FitKind.Kept, state.Fit.Kind);
    }, before: () => Saved("CCCCCC"));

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
            await Wait(dialog, 0.3);
            Assert.True(dialog.Sides.SideA.IsEnabled); // Some players stop for a moment when they jump.
            await Wait(dialog, 0.5);
            Assert.False(dialog.Sides.SideA.IsEnabled);
            Assert.StartsWith("The music is paused", dialog.Sides.Tip.Text);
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
            await Hear(dialog);
            Directory.CreateDirectory(TestsFile); // Something is in the way.
            await Click(dialog.Sides.BetterA);
            Assert.StartsWith("Couldn’t save", dialog.Sides.Tip.Text);
            Assert.True(dialog.RoundPanel.IsVisible);
            Directory.Delete(TestsFile);
            await Click(dialog.Sides.BetterA);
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
                Assert.Equal([false], _opened); // Nothing plays, so the app's own sample does.
                Assert.False(dialog.Sides.SampleToggle.IsEnabled);
                for (var i = 1; i <= 2; i++)
                {
                    Assert.StartsWith($"Round {i} ·", dialog.Counter.Text);
                    Assert.Equal("Playing", dialog.Sides.WordA.Text);
                    var (a, b) = (0, 0);
                    await Hear(dialog, () => a = Filters, () => b = Filters);
                    Assert.NotEqual(a > 0, b > 0);
                    await Click(dialog.Sides.Same);
                    Assert.False(dialog.Sides.Same.IsEnabled);
                }
            });
            Assert.Equal(", 2 rounds done", headphones.BlindDone.Text);
            Assert.True(Filters > 0); // Back to the corrected sound.
            headphones.Amount.Value = 50; // Another sound, another test.
            Assert.Equal("", headphones.BlindDone.Text);
        });
        Assert.Equal(0, state.EasingTest.Done);
        Assert.Equal(0, Filters);
    }, Jbl);

    [Fact]
    public Task A_round_of_the_headphones_is_about_one_song_and_one_preset() => Run(async (state, controller, window) =>
    {
        await Play(controller, "Paper Lanterns");
        await Open<HeadphonesWindow>(window, () => TestDialog.Invoke(window.HeadphonesHear), async headphones =>
            await Open<BlindTestWindow>(headphones, () => Follow(headphones.BlindLink), async dialog =>
            {
                await Hear(dialog);
                Assert.True(dialog.Sides.Same.IsEnabled);
                await Play(controller, "Paper Lanterns", artist: "Somebody Else");
                Assert.False(dialog.Sides.Same.IsEnabled);
                await Wait(dialog, 0.8);
                Assert.False(dialog.Sides.Same.IsEnabled);
                await Hear(dialog);
                Assert.True(dialog.Sides.Same.IsEnabled);
                var before = Written;
                controller.PickGenre(Genre.Electronic); // Both sides have it under them.
                await Task.Delay(150); // Changes of the preset are taken in a few times a second.
                await TestDialog.Idle();
                Assert.NotEqual(before, Written);
                Assert.False(dialog.Sides.Same.IsEnabled);
            }));
        Assert.Equal(0, controller.HeadphoneTest(state.Headphones ?? new HeadphoneSetting(HeadphoneCatalog.Default.Match(Jbl.Name)!.Correction()!, 1)).Done);
    }, Jbl);

    [Fact]
    public Task My_Sound_follows_the_artist_too() => Run(async (_, controller, window) =>
    {
        await Play(controller, "Paper Lanterns");
        await Settings(window);
        window.SettingsNav.SelectedItem = window.MySoundCategory;
        await TestDialog.Idle();
        await Open<SoundDnaWindow>(window, () => TestDialog.Invoke(window.CalibrateButton), async dialog =>
        {
            await Click(dialog.StartButton);
            foreach (var side in new[] { dialog.Sides.SideA, dialog.Sides.SideB })
            {
                await Click(side);
                _now += TimeSpan.FromSeconds(2.3);
                dialog.Player!.Tick();
            }
            Assert.True(dialog.Sides.BetterA.IsEnabled);
            await Play(controller, "Paper Lanterns", artist: "Somebody Else");
            Assert.Contains("Somebody Else", dialog.RoundOutput.Text);
            Assert.False(dialog.Sides.BetterA.IsEnabled);
        });
    });

    [Fact]
    public Task Recommends_the_headphones_side_that_won_every_round() => Run(async (state, controller, window) =>
    {
        await Open<HeadphonesWindow>(window, () => TestDialog.Invoke(window.HeadphonesHear), async headphones =>
        {
            async Task Test(bool correction, Func<BlindTestWindow, Task> end) =>
                await Open<BlindTestWindow>(headphones, () => Follow(headphones.BlindLink), async dialog =>
                {
                    if (dialog.ResultPanel.IsVisible) await Click(dialog.SecondButton);
                    for (var i = 0; i < 6; i++)
                    {
                        var a = 0;
                        await Hear(dialog, () => a = Filters);
                        await Click(a > 0 == correction ? dialog.Sides.BetterA : dialog.Sides.BetterB);
                    }
                    Assert.True(dialog.ResultPanel.IsVisible);
                    await end(dialog);
                });

            await Test(true, async dialog =>
            {
                Assert.Equal("You prefer the correction", dialog.ResultTitle.Text);
                Assert.Contains("6 of 6 times", dialog.Odds.Text);
                Assert.Null(state.Headphones?.Filters); // Only if the user says so.
                Assert.Equal("Use correction", dialog.FirstButton.Content);
                await Click(dialog.FirstButton);
            });
            Assert.NotNull(state.Headphones?.Filters);
            Assert.Equal(", you prefer the correction", headphones.BlindDone.Text);

            await Test(false, async dialog =>
            {
                Assert.Equal("You prefer the original sound", dialog.ResultTitle.Text);
                Assert.Equal("Turn it off", dialog.FirstButton.Content);
                await Click(dialog.FirstButton);
            });
            Assert.Null(state.Headphones?.Filters);
        });
        Assert.Equal(0, Filters);
    }, Jbl);

    [Fact]
    public Task Closes_both_windows_when_the_output_changes() => Run(async (state, controller, window) =>
    {
        await Open<HeadphonesWindow>(window, () => TestDialog.Invoke(window.HeadphonesHear), async headphones =>
            await Open<BlindTestWindow>(headphones, () => Follow(headphones.BlindLink), async dialog =>
            {
                await Click(dialog.Sides.SideA);
                controller.SelectOutputForTesting(Speakers);
                await TestDialog.Idle();
                Assert.False(dialog.IsVisible);
                Assert.False(headphones.IsVisible);
            }));
        Assert.Equal(0, Filters);
        Assert.DoesNotContain("Blind test", Written);
    }, Jbl);

    /// <summary>The four seconds heard just before are the ones that repeat, so they are measured and not the whole song.</summary>
    [Fact]
    public Task Matches_the_loudness_of_the_passage() => Run(async (_, controller, window) =>
    {
        await Play(controller, "Paper Lanterns", Bassy);
        var bright = new float[SongListener.Rate * 2 * 5];
        for (var i = 0; i < bright.Length; i++)
            bright[i] = (float)(0.01 * Math.Sin(i / 2 * 2 * Math.PI * 125 / SongListener.Rate) + 0.05 * Math.Sin(i / 2 * 2 * Math.PI * 4000 / SongListener.Rate));
        _listener!.Push(bright);
        var passage = _listener.Recent()!;
        for (var i = 0; i < 40 && !Written.Contains("Preset: Rock"); i++) await Task.Delay(50); // The preset glides in.
        await Task.Delay(500);
        var before = Written;
        double Loudness(IReadOnlyList<double> heard) => EqPreset.Create(Genre.Flat, Regex.Match(Written, "GraphicEQ: (.*)").Groups[1].Value.Split(';')
            .Select(b => double.Parse(b.Trim().Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture)).ToArray()).LoudnessWith(null, heard) + Preamp;
        await Settings(window);
        window.SettingsNav.SelectedItem = window.MySoundCategory;
        await TestDialog.Idle();
        await Open<SoundDnaWindow>(window, () => TestDialog.Invoke(window.CalibrateButton), async dialog =>
        {
            await Click(dialog.StartButton);
            foreach (var heard in new[] { passage, MeasuredMusic.Between(passage, Bassy.Bands) }) // The next round has other seconds.
            {
                var a = Loudness(heard);
                _now += TimeSpan.FromSeconds(2.3);
                dialog.Player!.Tick();
                await Click(dialog.Sides.SideB);
                Assert.Equal(a, Loudness(heard), 0.16);
                _now += TimeSpan.FromSeconds(2.3);
                dialog.Player.Tick();
                await Click(dialog.Sides.Same);
            }
        });
        Assert.Equal(before, Written); // Cancelled: exactly what played before.
        Assert.True(_listening);
    });

    [Fact]
    public Task The_source_is_the_song_and_its_player_and_changes_once() => Run(async (state, controller, window) =>
    {
        var seen = new List<string>();
        state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.MusicSource)) seen.Add($"{state.TrackTitle}/{state.Artist}/{state.IsPlaying}/{state.MusicSource is not null}");
        };
        void Now(string title, string artist, bool playing, string app = "Spotify", string album = "") =>
            controller.OnMediaChangedForTesting(new TrackInfo(title, artist, album), playing, app);
        Now("Intro", "One", true);
        Now("Intro", "One", true); // The cover arrived.
        Now("Intro", "Two", true);
        Now("Intro", "Two", false);
        Now("Outro", "Two", false);
        Now("Outro", "Two", true);
        Now("Outro", "Two", true, album: "Live");
        Now("Outro", "Two", true, "chrome", "Live");
        controller.OnMediaChangedForTesting(null, false, "");
        Assert.Equal(["Intro/One/True/True", "Intro/Two/True/True", "Intro/Two/False/False", "Outro/Two/True/True", "Outro/Two/True/True",
            "Outro/Two  ·  chrome/True/True", "Nothing playing/Play a song in Spotify/False/False"], seen);
        await TestDialog.Idle();
    });

    /// <summary>My Sound's calibration on the same engine: the real window, with the loudness of the playing song.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task My_Sound_compares_at_the_same_loudness(bool sample) => Run(async (state, controller, window) =>
    {
        await Play(controller, "Paper Lanterns", Bassy);
        var heard = sample ? AutoEqController.SampleReading.Value!.Bands : Bassy.Bands;
        // What the file plays, as loud as it is in what was measured. The file has a tenth of a dB.
        double Loudness()
        {
            var bands = Regex.Match(Written, "GraphicEQ: (.*)").Groups[1].Value.Split(';')
                .Select(b => double.Parse(b.Trim().Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Assert.Equal(EqBands.Count, bands.Length);
            return EqPreset.Create(Genre.Flat, bands).LoudnessWith(null, heard) + Preamp;
        }
        await Settings(window);
        window.SettingsNav.SelectedItem = window.MySoundCategory;
        await TestDialog.Idle();
        await Open<SoundDnaWindow>(window, () => TestDialog.Invoke(window.CalibrateButton), async dialog =>
        {
            async Task Pass(double seconds)
            {
                _now += TimeSpan.FromSeconds(seconds);
                dialog.Player!.Tick();
                await TestDialog.Idle();
            }
            Assert.Equal("Your song: Paper Lanterns", dialog.SongTitle.Text);
            if (sample) dialog.UseSample.IsChecked = true;
            await Click(dialog.StartButton);
            Assert.Equal([!sample], _opened);
            Assert.False(_listening); // The same four seconds aren't the song.
            while (dialog.Comparing is null)
            {
                var a = (Written, Loudness: Loudness());
                Assert.Contains("My Sound", a.Written);
                await Pass(2.3);
                await Click(dialog.Sides.SideB);
                Assert.NotEqual(a.Written, Written);
                Assert.Equal(a.Loudness, Loudness(), 0.16);
                await Pass(2.3);
                await Click(dialog.Sides.BetterA);
            }
            var after = Loudness();
            await Click(dialog.ResultSides.SideA);
            Assert.Equal(after, Loudness(), 0.16);
            await Click(dialog.SaveButton);
        });
        Assert.True(state.ProfileEnabled);
        Assert.True(_listening);
        Assert.DoesNotContain("My Sound", Written);
    });
}

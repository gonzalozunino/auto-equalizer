using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>The view that tells what the playing song sounds like. A fake ear takes the place of Windows' capture.</summary>
[Collection(WpfCollection.Name)]
public class SongTests(WpfThread wpf)
{
    private sealed class Ear : IDisposable
    {
        public required string Player;
        public required SongListener Listener;
        public required Action<SongMonitor.Report> Report;
        public required Action Failed;
        public bool Closed;
        public void Dispose() => Closed = true;
    }

    private static readonly SongReading Reading = new([5.5, 5, 3, 0.8, -0.2, -1.2, -3.6, -3.4, 0.4, 1.4], [5.3, 3.4, 0.3, -1, -3.5, 0.9], 8.4, null, 21);
    private readonly List<Ear> _ears = [];

    private Task Run(Func<AppState, AutoEqController, MainWindow, Task> steps, double width = 800, double height = 800) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-song-");
        try
        {
            var state = new AppState { OnlineLookup = false };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName)
            {
                WatchingOutputForTesting = true,
                IgnoresRealCallsForTesting = true,
                EarForTesting = (player, listener, report, failed) =>
                {
                    var ear = new Ear { Player = player, Listener = listener, Report = report, Failed = failed };
                    _ears.Add(ear);
                    return ear;
                },
            };
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false, Width = width, Height = height };
            try
            {
                window.Show();
                await TestDialog.Idle();
                await steps(state, controller, window);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    private static void Play(AppState state, AutoEqController controller, string title = "Paper Lanterns", bool playing = true,
        string album = "", string player = "Spotify") =>
        controller.OnMediaChangedForTesting(new TrackInfo(title, "The Night Trams", album), playing, player);

    private async Task Hear(double seconds, SongReading? reading = null, double quiet = 0)
    {
        _ears[^1].Report(new SongMonitor.Report(seconds, reading, quiet));
        await TestDialog.Idle();
    }

    [Fact]
    public Task Nothing_is_heard_until_the_user_turns_it_on() => Run(async (state, controller, window) =>
    {
        Play(state, controller);
        await TestDialog.Idle();
        Assert.True(window.EarChip.IsVisible);
        Assert.Equal("What's in this song. What's in this song?", AutomationProperties.GetName(window.EarChip));
        TestDialog.Invoke(window.EarChip);
        await TestDialog.Idle();
        Assert.True(window.WhyPanel.Song.TurnOnButton.IsVisible);
        Assert.False(window.BrowsePanel.IsVisible);
        Assert.Empty(_ears);

        TestDialog.Invoke(window.WhyPanel.Song.NotNowButton);
        await TestDialog.Idle();
        Assert.False(window.WhyPanel.IsVisible);
        Assert.False(state.ListenToSongs);
        Assert.Empty(_ears);

        TestDialog.Invoke(window.EarChip);
        TestDialog.Invoke(window.WhyPanel.Song.TurnOnButton);
        await TestDialog.Idle();
        Assert.True(state.ListenToSongs);
        Assert.Equal("Spotify", Assert.Single(_ears).Player);
        Assert.True(window.WhyPanel.Song.Progress.IsVisible);

        state.ListenToSongs = false; // From Settings.
        Assert.True(_ears[0].Closed);
        Assert.Equal(EarStatus.Off, state.Ear.Status);
    });

    [Fact]
    public Task The_bars_follow_a_song_longer_than_its_reading() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await Hear(SongListener.SecondsMax, Reading);
        Assert.False(_ears[0].Closed);
        Assert.Same(_ears[0].Listener, state.SpectrumSource);
        Assert.Equal(EarStatus.Ready, state.Ear.Status);
        await Hear(SongListener.SecondsMax, Reading, quiet: 60); // A long silence doesn't spoil a finished reading.
        Assert.Equal(EarStatus.Ready, state.Ear.Status);
    });

    [Fact]
    public Task Shows_the_reading_and_points_at_a_zone() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await TestDialog.Idle();
        TestDialog.Invoke(window.EarChip);
        await Hear(10);
        Assert.Equal(0.5, window.WhyPanel.Song.Progress.Value);
        Assert.False(window.WhyAfter.IsVisible); // Only typical music so far.

        await Hear(21, Reading);
        Assert.Equal("Deep bass · Soft detail", state.Ear.Label);
        Assert.Equal("Deep bass · Soft detail", window.WhyEffect.Text);
        var rows = window.WhyPanel.Song.Zones.Children.Cast<Button>().ToArray();
        Assert.Equal(6, rows.Length);
        Assert.StartsWith("Presence, 2–6 kHz. Less. ", AutomationProperties.GetName(rows[4]));
        Assert.Equal(Reading.Bands, window.MainEq.Explained!.After);
        Assert.Equal(-1, window.MainEq.Explained!.Zone);

        TestDialog.Invoke(rows[4]);
        await TestDialog.Idle();
        Assert.Equal(4, window.MainEq.Explained!.Zone);
        Assert.StartsWith("Makes words clear.", window.WhyPanel.Song.Meaning.Text);

        TestDialog.Invoke(window.WhyPanel.WhyTab);
        await TestDialog.Idle();
        Assert.False(window.WhyPanel.Song.IsVisible);
        Assert.True(window.WhyPanel.Lines.IsVisible);
        Assert.False(window.MainEq.Explained!.IsSong);
        await Hear(22, Reading); // Doesn't take the graph back.
        Assert.False(window.MainEq.Explained!.IsSong);
        TestDialog.Invoke(window.WhyPanel.SongTab);
        await TestDialog.Idle();
        Assert.True(window.MainEq.Explained!.IsSong);
        TestDialog.Invoke(window.WhyPanel.DoneButton);
        await TestDialog.Idle();
        Assert.Null(window.MainEq.Explained);
        Assert.True(window.BrowsePanel.IsVisible);
    });

    [Fact]
    public Task Each_song_starts_over_and_a_pause_does_not() => Run(async (state, controller, _) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await Hear(12);
        Play(state, controller, playing: false);
        Assert.True(_ears[0].Closed);
        Assert.Equal(EarStatus.Paused, state.Ear.Status);
        await Hear(13); // Too late.
        Assert.Equal(EarStatus.Paused, state.Ear.Status);
        Play(state, controller);
        Assert.Equal(2, _ears.Count);
        Assert.Same(_ears[0].Listener, _ears[1].Listener);
        Assert.Equal(0.6, state.Ear.Progress, 3);
        await Hear(21, Reading);
        Play(state, controller, playing: false);
        Assert.Equal(EarStatus.Ready, state.Ear.Status); // Still true of the song.

        Play(state, controller, "Another song");
        Assert.NotSame(_ears[1].Listener, _ears[2].Listener);
        Assert.Equal(EarStatus.Listening, state.Ear.Status);
        Assert.Null(state.Ear.Reading);
        controller.OnMediaChangedForTesting(null, false, "");
        Assert.True(_ears[2].Closed);
        Assert.Equal(3, _ears.Count);
    });

    [Fact]
    public Task Says_when_it_cant_hear() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await TestDialog.Idle();
        TestDialog.Invoke(window.EarChip);
        await Hear(0, quiet: 9);
        Assert.Equal("No reading here", state.Ear.Label);
        Assert.True(window.WhyPanel.Song.MessageRetryButton.IsVisible);
        await Hear(1); // The sound came back.
        Assert.Equal(EarStatus.Listening, state.Ear.Status);

        _ears[^1].Failed();
        await TestDialog.Idle();
        Assert.Equal(EarStatus.Interrupted, state.Ear.Status);
        TestDialog.Invoke(window.WhyPanel.Song.MessageRetryButton);
        await TestDialog.Idle();
        Assert.Equal(2, _ears.Count);
        Assert.True(_ears[0].Closed);
        Assert.Equal(EarStatus.Listening, state.Ear.Status);
    });

    [Fact]
    public Task Can_go_on_after_a_failure() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await TestDialog.Idle();
        TestDialog.Invoke(window.EarChip);
        await Hear(21, Reading);
        _ears[0].Failed();
        await TestDialog.Idle();
        Assert.True(_ears[0].Closed);
        Assert.Equal(EarStatus.Interrupted, state.Ear.Status);
        Assert.True(window.WhyPanel.Song.RetryButton.IsVisible);
        Assert.Equal(Reading, state.Ear.Reading); // Still true of the song.
        Assert.True(window.WhyPanel.Song.Zones.IsVisible);
        Play(state, controller); // The player repeats itself: no loop of failures.
        Assert.Single(_ears);

        TestDialog.Invoke(window.WhyPanel.Song.RetryButton);
        await TestDialog.Idle();
        Assert.Equal(2, _ears.Count);
        Assert.Same(_ears[0].Listener, _ears[1].Listener);
        await Hear(22, Reading);
        Assert.Equal(EarStatus.Ready, state.Ear.Status);
    });

    [Fact]
    public Task Says_when_the_sound_stops_after_a_reading() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await TestDialog.Idle();
        TestDialog.Invoke(window.EarChip);
        await Hear(21, Reading);
        Assert.False(window.WhyPanel.Song.RetryButton.IsVisible);
        await Hear(21, Reading, quiet: 12);
        Assert.Equal(EarStatus.Interrupted, state.Ear.Status);
        Assert.True(window.WhyPanel.Song.RetryButton.IsVisible);
        Assert.True(window.WhyPanel.Song.Zones.IsVisible);
        Assert.Equal(Reading.Bands, window.MainEq.Explained!.After);

        await Hear(22, Reading with { Seconds = 22 }); // The sound came back by itself.
        Assert.Equal(EarStatus.Ready, state.Ear.Status);
        Assert.False(window.WhyPanel.Song.RetryButton.IsVisible);

        await Hear(22, Reading, quiet: 12);
        TestDialog.Invoke(window.WhyPanel.Song.RetryButton);
        await TestDialog.Idle();
        Assert.True(_ears[0].Closed);
        Assert.Same(_ears[0].Listener, _ears[1].Listener);
        Assert.Equal(EarStatus.Ready, state.Ear.Status);
        await Hear(22, Reading, quiet: 12);
        Play(state, controller, playing: false);
        Assert.Equal(EarStatus.Ready, state.Ear.Status); // A pause isn't a failure.
    });

    [Fact]
    public Task Another_album_is_another_recording() => Run(async (state, controller, _) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await Hear(12);
        Play(state, controller, album: "Studio"); // The player sent it late.
        Assert.Single(_ears);
        Play(state, controller);
        Assert.Single(_ears);
        await Hear(21, Reading);

        Play(state, controller, album: "Live");
        Assert.True(_ears[0].Closed);
        Assert.Null(state.Ear.Reading);
        Assert.NotSame(_ears[0].Listener, _ears[1].Listener);
    });

    private static readonly AudioContext Call = new(AudioContextKind.Call, "Call", "Google Chrome is using your microphone");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Never_listens_during_a_call(bool pauseEq) => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        state.PauseForCalls = pauseEq;
        Play(state, controller, player: "Chrome");
        await Hear(12);
        controller.UpdateCallContext(Call, TimeSpan.Zero);
        Assert.True(_ears[0].Closed); // At the first sign, before the EQ pauses.
        Assert.Equal(EarStatus.InCall, state.Ear.Status);
        controller.UpdateCallContext(Call, TimeSpan.FromSeconds(5));
        Assert.Equal(pauseEq, state.InCall);
        controller.OverrideCall(); // "Resume EQ" is about the EQ.
        controller.UpdateCallContext(Call, TimeSpan.FromSeconds(7));
        await Hear(21, Reading); // Too late.
        Play(state, controller, "Another song", player: "Chrome");
        Assert.Single(_ears);
        Assert.Equal(EarStatus.InCall, state.Ear.Status);
        await TestDialog.Idle();
        TestDialog.Invoke(window.EarChip);
        await TestDialog.Idle();
        Assert.Equal("Paused for your call", window.WhyPanel.Song.MessageTitle.Text);

        controller.UpdateCallContext(null, TimeSpan.FromSeconds(9));
        Assert.Single(_ears);
        controller.UpdateCallContext(null, TimeSpan.FromSeconds(13));
        Assert.Equal(2, _ears.Count);
        Assert.Equal(EarStatus.Listening, state.Ear.Status);
    });

    [Fact]
    public Task Notices_a_call_while_the_user_speaks_to_the_assistant() => Run(async (state, controller, _) =>
    {
        AudioContext? call = null;
        controller.FindCallForTesting = () => call;
        controller.IgnoresRealCallsForTesting = false;
        state.PauseForCalls = state.ListenToSongs = true;
        Play(state, controller, player: "Chrome");
        controller.SetListening(true);
        Assert.False(_ears[0].Closed);
        call = Call;
        for (var i = 0; i < 100 && !_ears[0].Closed; i++) await Task.Delay(100);
        Assert.True(_ears[0].Closed);
        Assert.Equal(EarStatus.InCall, state.Ear.Status);
        await Task.Delay(5000); // Longer than the EQ waits before it pauses.
        Assert.False(state.InCall); // The EQ stays as it is until the user finishes speaking.
        controller.SetListening(false);
        for (var i = 0; i < 100 && !state.InCall; i++) await Task.Delay(100);
        Assert.True(state.InCall);
    });

    [Fact]
    public Task Goes_on_with_the_same_song_after_a_call() => Run(async (state, controller, _) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await Hear(12);
        controller.UpdateCallContext(Call, TimeSpan.Zero);
        controller.UpdateCallContext(null, TimeSpan.FromSeconds(2));
        controller.UpdateCallContext(null, TimeSpan.FromSeconds(6));
        Assert.Same(_ears[0].Listener, _ears[1].Listener);
        Assert.Equal(0.6, state.Ear.Progress, 3);
    });

    [Fact]
    public Task The_chip_stays_when_the_genre_is_unknown() => Run(async (state, controller, window) =>
    {
        Play(state, controller); // The online lookup is off.
        await TestDialog.Idle();
        Assert.True(state.ShowNotFound);
        Assert.False(state.ShowNotFoundText);
        Assert.True(window.EarChip.IsVisible);
    });

    [Theory]
    [InlineData(800, 800)]
    [InlineData(680, 640)]
    public Task Fits_with_an_interruption_and_the_unknown_genre_message(double width, double height) => Run(async (state, _, window) =>
    {
        // Without a real track, so nothing is looked up online.
        state.HasTrack = state.OnlineLookup = state.GenreNotFound = true;
        state.Ear = new SongEar(EarStatus.Interrupted, 1, Reading);
        await TestDialog.Idle();
        Assert.True(state.ShowNotFoundText);
        TestDialog.Invoke(window.EarChip);
        await TestDialog.Idle();
        var panel = window.WhyPanel;
        var bottom = panel.TranslatePoint(new Point(0, panel.ActualHeight), window.Body).Y;
        Assert.True(bottom <= window.Body.ActualHeight + 0.5, $"The panel ends at {bottom} of {window.Body.ActualHeight}.");
        Assert.True(window.MainEq.ActualHeight > 60);
    }, width, height);

    // The deep bass is over what most rock songs have.
    private static readonly SongReading Long = Reading with { Seconds = 61 };

    private static void Found(AutoEqController controller, Genre? genre, string title = "Paper Lanterns", string album = "") =>
        controller.CompleteGenreLookup(new TrackInfo(title, "The Night Trams", album), new GenreResult(genre, genre is null ? [] : [new GenreTag(genre.ToString()!)]));

    private static double[] Heard(AutoEqController controller) => controller.Layers()[^1].After.ToArray();

    [Fact]
    public Task Offers_to_ease_the_preset_and_takes_it_back() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await TestDialog.Idle();
        TestDialog.Invoke(window.EarChip);
        var song = window.WhyPanel.Song;
        await Hear(21, Reading);
        Assert.Equal(FitKind.Early, state.Fit.Kind);
        Assert.Equal("Comparing with rock…", song.FitTitle.Text);
        Assert.False(song.EaseButton.IsVisible);

        await Hear(61, Long);
        Assert.Equal(FitKind.Offer, state.Fit.Kind);
        Assert.Equal("More deep bass than most rock songs", song.FitTitle.Text);
        Assert.Equal("Deep bass · Ease it?", state.SongLabel);
        Assert.Equal("Ease the bass", song.EaseButton.Content);
        Assert.Contains("Above usual", AutomationProperties.GetName(song.Zones.Children.Cast<Button>().First()));
        var preset = state.Gains.ToArray();
        Assert.Equal(preset, Heard(controller)); // Asking changes nothing.

        TestDialog.Invoke(song.EaseButton);
        await TestDialog.Idle();
        Assert.Equal(FitKind.Eased, state.Fit.Kind);
        Assert.Equal(preset, state.Gains);
        var eased = Heard(controller);
        Assert.InRange(eased[0], preset[0] - 2, preset[0] - 1);
        Assert.Equal(preset.Skip(3), eased.Skip(3));
        Assert.True(song.UndoButton.IsVisible);
        Assert.False(song.EaseButton.IsVisible);
        Assert.Equal("Deep bass · Eased", state.SongLabel);
        TestDialog.Invoke(window.WhyPanel.WhyTab);
        await TestDialog.Idle();
        Assert.Contains(controller.Layers(), l => l.Kind == SoundLayerKind.Song);
        TestDialog.Invoke(window.WhyPanel.DoneButton);
        await TestDialog.Idle();
        Assert.True(window.EaseLegend.IsVisible);
        Assert.Equal(eased, window.MainEq.OutputGains);

        state.PreviewGains = preset; // The editor plays what it shows.
        Assert.Equal(preset, Heard(controller));
        state.PreviewGains = null;

        TestDialog.Invoke(window.EarChip);
        await TestDialog.Idle();
        TestDialog.Invoke(song.UndoButton);
        await TestDialog.Idle();
        Assert.Equal(FitKind.Offer, state.Fit.Kind);
        Assert.Equal(preset, Heard(controller));
        Assert.False(window.EaseLegend.IsVisible);
        TestDialog.Invoke(song.KeepButton);
        await TestDialog.Idle();
        Assert.Equal("Keeping the Rock preset for this song", song.FitTitle.Text);
        await Hear(130, Long with { Seconds = 130 });
        Assert.Equal(FitKind.Kept, state.Fit.Kind);
    });

    [Fact]
    public Task Starts_eased_the_next_time_and_forgets() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long);
        controller.AnswerOffer(EaseChoice.Ease);
        Assert.Equal(1, state.RememberedSongs);

        Play(state, controller, "Another song");
        Found(controller, Genre.Rock, "Another song");
        Assert.Null(state.Easing);
        Assert.Equal(state.Gains, Heard(controller));

        Play(state, controller);
        Assert.Equal(Long.Zones, state.Ear.Reading!.Zones);
        Found(controller, Genre.Rock);
        Assert.Equal(FitKind.Eased, state.Fit.Kind);
        await Hear(3);
        Assert.Equal(FitKind.Eased, state.Fit.Kind);
        state.SuggestEasing = false; // Only about new offers.
        Assert.NotNull(state.Easing);

        controller.ChooseGenre(Genre.Classical, ChoiceScope.Song); // The answer was about rock.
        Assert.NotEqual(FitKind.Eased, state.Fit.Kind);
        Assert.Null(state.Easing);
        controller.ChooseGenre(Genre.Rock, ChoiceScope.Song);
        Assert.NotNull(state.Easing);

        // It asks first, and closing the question keeps everything.
        // The click returns only once the question closes, so what closes it is queued before.
        string? asked = null;
        _ = window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            Window box = window.OwnedWindows.OfType<Wpf.Ui.Controls.MessageBox>().Single();
            asked = box.Title;
            box.Close();
        });
        window.ForgetSongsButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal("Forget all songs?", asked);
        await TestDialog.Idle();
        Assert.True(state.HasRememberedSongs);
        Assert.NotNull(state.Easing);

        window.ForgetSongs();
        Assert.Equal(0, state.RememberedSongs);
        Assert.False(state.HasRememberedSongs);
        Assert.Null(state.Easing);
        Assert.Equal(state.Gains, Heard(controller));
    });

    [Fact]
    public Task Keeps_nothing_when_it_shouldnt_remember() => Run(async (state, controller, _) =>
    {
        state.ListenToSongs = true;
        state.RememberSongs = false;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long);
        controller.AnswerOffer(EaseChoice.Ease);
        Assert.NotNull(state.Easing);
        Assert.Equal(0, state.RememberedSongs);
        Play(state, controller, "Another song");
        Play(state, controller);
        Found(controller, Genre.Rock);
        Assert.Null(state.Ear.Reading);
        Assert.Null(state.Easing);
    });

    [Fact]
    public Task Forgetting_leaves_only_what_was_heard_now() => Run(async (state, controller, _) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long);
        controller.AnswerOffer(EaseChoice.Ease);
        Play(state, controller, "Another song");
        Found(controller, Genre.Rock, "Another song");
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(5);
        Assert.NotNull(state.Easing);
        Assert.True(controller.ForgetSongs());
        Assert.Null(state.Ear.Reading);
        Assert.Equal((EarStatus.Listening, 0.25), (state.Ear.Status, state.Ear.Progress));
        Assert.Equal(SongFit.None, state.Fit);
        Assert.Null(state.Easing);

        await Hear(61, Long); // Compared again with what is heard now.
        Assert.Equal(FitKind.Offer, state.Fit.Kind);
        controller.AnswerOffer(EaseChoice.Ease);
        controller.HoldsLookupsForTesting = state.OnlineLookup = true;
        Play(state, controller, "Slow lookup");
        Assert.True(state.EasingIsPrevious);
        Assert.True(controller.ForgetSongs());
        Assert.Null(state.Easing);
    });

    [Fact]
    public Task Turning_the_memory_off_stops_using_it() => Run(async (state, controller, _) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long);
        controller.AnswerOffer(EaseChoice.Ease);
        state.RememberSongs = false; // This answer is from now.
        Assert.NotNull(state.Easing);
        state.RememberSongs = true;

        Play(state, controller, "Another song");
        Play(state, controller);
        Found(controller, Genre.Rock);
        Assert.NotNull(state.Easing);
        state.RememberSongs = false;
        Assert.Null(state.Easing);
        Assert.Null(state.Ear.Reading);
        state.RememberSongs = true;
        Assert.NotNull(state.Easing);
        Assert.NotNull(state.Ear.Reading);
    });

    [Fact]
    public Task The_bars_agree_with_the_answer() => Run(async (state, controller, window) =>
    {
        var balanced = Reading with { Zones = [0, 0, 0, 0, 0, 0] };
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long);
        controller.AnswerOffer(EaseChoice.Keep);
        await Hear(130, balanced with { Seconds = 130 });
        Assert.Equal(FitKind.Kept, state.Fit.Kind);
        Assert.Equal(Long.Zones, state.Ear.Reading!.Zones);

        controller.ChooseGenre(Genre.Metal, ChoiceScope.Song); // The answer was about rock.
        await Hear(131, balanced with { Seconds = 131 });
        Assert.Equal(balanced.Zones, state.Ear.Reading!.Zones);
        Assert.Equal(FitKind.Fits, state.Fit.Kind);
    });

    [Fact]
    public Task Easing_goes_with_a_session() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long);
        controller.AnswerOffer(EaseChoice.Ease);
        Assert.Equal(Heard(controller), state.SessionGains); // The overlay shows these.
        const string phrase = "Late at night";
        controller.StartSession(new SoundSession(phrase, SoundAssistant.Suggest(phrase)!, 1));
        await TestDialog.Idle();
        Assert.Equal(Heard(controller), state.SessionGains);
        Assert.Equal(Heard(controller), window.MainEq.OutputGains);
    });

    private static string Written(AutoEqController controller) =>
        File.ReadAllText(Path.Combine(controller.Apo.ConfigDir!, ApoConfig.PresetFileName));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Accepting_during_a_comparison_plays_the_eased_preset(bool trueBypass) => Run(async (state, controller, _) =>
    {
        state.ApoState = ApoState.Ready;
        state.TrueBypass = trueBypass;
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long);
        await Task.Delay(350);
        Assert.True(controller.SetBypass(true));
        Assert.Contains("31 0.0;", Written(controller));

        controller.Apo.WriteFilter = () => false; // Equalizer APO has the file open.
        controller.AnswerOffer(EaseChoice.Ease);
        Assert.True(state.Bypassed);
        Assert.StartsWith("Couldn't", state.Status);
        controller.Apo.WriteFilter = null;
        controller.AnswerOffer(EaseChoice.Ease);
        Assert.False(state.Bypassed);
        Assert.Contains("Preset: Rock.", Written(controller));
        Assert.Contains("31 1.0;", Written(controller));
        await Task.Delay(400);
        Assert.Contains("31 1.0;", Written(controller));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Easing_never_plays_the_rest_louder(bool smooth) => Run(async (state, controller, _) =>
    {
        state.ApoState = ApoState.Ready;
        state.SmoothTransitions = smooth;
        state.GenrePresets.Set(Genre.Rock, [12, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long with { Zones = [6, 0, 0, 0, 0, 0] });
        controller.SetListening(true);
        controller.SetListening(false);
        Assert.Contains("Preamp: -13.0", Written(controller));
        controller.AnswerOffer(EaseChoice.Ease);
        for (var i = 0; i < 100 && controller.IsGlideActive; i++)
        {
            Assert.Contains("Preamp: -13.0", Written(controller));
            await Task.Delay(20);
        }
        Assert.Contains("31 10.0;", Written(controller));
        Assert.Contains("Preamp: -13.0", Written(controller));
        Assert.True(controller.SetBypass(true));
        Assert.True(controller.SetBypass(false));
        Assert.Contains("Preamp: -13.0", Written(controller));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_assistant_compares_at_the_eased_volume(bool songChanges) => Run(async (state, controller, _) =>
    {
        state.ApoState = ApoState.Ready;
        controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Test", OutputStatus.Registered));
        state.GenrePresets.Set(Genre.Rock, [12, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long with { Zones = [6, 0, 0, 0, 0, 0] });
        controller.AnswerOffer(EaseChoice.Ease);
        await Task.Delay(300);
        Assert.Contains("Preamp: -13.0", Written(controller));
        var basis = controller.SessionBasis();
        var suggested = SoundAssistant.Suggest("more treble")!.Apply(basis, 1);
        if (songChanges)
        {
            Play(state, controller, "Another song");
            Found(controller, Genre.Rock, "Another song");
            Assert.Null(state.Easing);
        }
        Assert.True(controller.CompareSuggestion(basis, suggested, after: false));
        Assert.Contains("Preamp: -13.0", Written(controller));
        Assert.True(controller.CompareSuggestion(basis, suggested, after: true));
        // As loud as the other side, in this very song if it was measured: the extra treble is taken back from the pre-amp.
        var song = songChanges ? null : Long.Bands;
        EqPreset before = EqPreset.Create(Genre.Flat, basis), after = EqPreset.Create(Genre.Flat, suggested);
        var preamp = -13 + before.LoudnessWith(null, song) - after.LoudnessWith(null, song);
        Assert.Contains(FormattableString.Invariant($"Preamp: {preamp:0.0}"), Written(controller));
        controller.EndSuggestion();
        Assert.Contains("Preamp: -13.0", Written(controller));
    });

    [Theory]
    [InlineData("""{"ListenToSongs":true}""", false)] // Turned on before the app remembered songs.
    [InlineData("""{"ListenToSongs":true,"RememberSongs":true}""", true)]
    [InlineData("""{"RememberSongs":false}""", false)]
    [InlineData("{}", true)]
    public void Asks_before_remembering_for_those_who_listened_already(string json, bool remembers)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            Assert.Equal(remembers, Settings.Load(path).RememberSongs);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public Task A_late_album_brings_its_own_memory() => Run(async (state, controller, _) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await Hear(61, Long);
        controller.AnswerOffer(EaseChoice.Ease);
        Play(state, controller, "Another song");
        Play(state, controller);
        Assert.NotNull(state.Ear.Reading);
        Play(state, controller, album: "Live"); // Another recording, never heard.
        Assert.Null(state.Ear.Reading);
        Found(controller, Genre.Rock, album: "Live");
        Assert.Null(state.Easing);
    });

    [Theory]
    [InlineData(0.1, 2, "bass")]
    [InlineData(0.6, 1.5, "bass")]
    [InlineData(1.5, 1.5, "deep bass")]
    public void Names_what_changes_most(double sub, double bass, string expected)
    {
        var fit = new SongFit(FitKind.Offer, Genre.Rock, new PresetEase(new double[10], [sub, bass, 0, 0, 0, 0], new double[6]));
        Assert.Equal($"More {expected} than most rock songs", fit.Title);
        Assert.Equal("Ease the bass", fit.Action);
    }

    [Fact]
    public Task Only_compares_the_preset_of_the_songs_genre() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, null);
        await Hear(61, Long);
        TestDialog.Invoke(window.EarChip);
        await TestDialog.Idle();
        Assert.Equal("No genre found for this song", window.WhyPanel.Song.FitTitle.Text);
        Assert.False(window.WhyPanel.Song.EaseButton.IsVisible);

        Found(controller, Genre.Rock);
        controller.AnswerOffer(EaseChoice.Ease);
        Assert.NotNull(state.Easing);
        state.ActiveCustom = state.Customs[0];
        Assert.Null(state.Easing);
        Assert.Equal(SongFit.None, state.Fit);
        state.ActiveCustom = null;
        Assert.NotNull(state.Easing);
        state.ListenToSongs = false;
        Assert.Null(state.Easing);
        Assert.Equal(state.Gains, Heard(controller));
    });

    [Theory]
    [InlineData(800, 800)]
    [InlineData(680, 640)]
    [InlineData(1400, 900)]
    public Task Fits_with_an_offer(double width, double height) => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        Found(controller, Genre.Rock);
        await TestDialog.Idle();
        TestDialog.Invoke(window.EarChip);
        await Hear(61, Long with { Contrast = 4 });
        var panel = window.WhyPanel;
        Assert.True(panel.Song.EaseButton.IsVisible);
        var bottom = panel.TranslatePoint(new Point(0, panel.ActualHeight), window.Body).Y;
        Assert.True(bottom <= window.Body.ActualHeight + 0.5, $"The panel ends at {bottom} of {window.Body.ActualHeight}.");
        Assert.True(window.MainEq.ActualHeight > 60);
        foreach (Button row in panel.Song.Zones.Children) Assert.InRange(row.ActualWidth, 300, panel.ActualWidth);
    }, width, height);

    /// <summary>Windows' real capture, on a computer that may have no sound: it must answer or fail, never hang or throw.</summary>
    [Fact]
    public async Task The_real_capture_starts_and_stops()
    {
        var listener = new SongListener();
        var answer = new TaskCompletionSource();
        using (new SongMonitor(System.Diagnostics.Process.GetCurrentProcess().ProcessName, listener, _ => answer.TrySetResult(), () => answer.TrySetResult()))
            await answer.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var missing = new TaskCompletionSource();
        using (new SongMonitor("no such app", listener, _ => { }, () => missing.TrySetResult()))
            await missing.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Theory]
    [InlineData(800, 800)]
    [InlineData(680, 640)]
    [InlineData(1400, 900)]
    public Task Fits_or_scrolls(double width, double height) => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(state, controller);
        await TestDialog.Idle();
        TestDialog.Invoke(window.EarChip);
        await Hear(70, Reading with { Contrast = 4 });
        var panel = window.WhyPanel;
        var bottom = panel.TranslatePoint(new Point(0, panel.ActualHeight), window.Body).Y;
        Assert.True(bottom <= window.Body.ActualHeight + 0.5, $"The panel ends at {bottom} of {window.Body.ActualHeight}.");
        Assert.True(window.MainEq.ActualHeight > 60);
        foreach (Button row in panel.Song.Zones.Children) Assert.InRange(row.ActualWidth, 300, panel.ActualWidth);
    }, width, height);
}

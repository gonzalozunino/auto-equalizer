using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>"Why does this sound boomy?", from the words to what Equalizer APO plays.</summary>
[Collection(WpfCollection.Name)]
public class SongAskTests(WpfThread wpf)
{
    private sealed class Ear(Action<SongMonitor.Report> report) : IDisposable
    {
        public readonly Action<SongMonitor.Report> Report = report;
        public void Dispose() { }
    }

    // 3 dB over what most rock songs have in the bass, and most of it near 90 Hz.
    private static readonly SongReading Heavy = new([0, 4, 5, 2, 0, 0, 0, 0, 0, 0], [0, 5, 1.5, 0, 0, 0], 10, null, 61)
    {
        Detail = [.. SongReading.DetailHz.Select(hz => 6 - 3 * Math.Abs(Math.Log2(hz / 90)))],
    };
    private static readonly SongReading Usual = Heavy with { Zones = [0, 1, 0, 0, 0, 0] };

    private readonly List<Ear> _ears = [];
    private string _folder = "";

    private Task Run(Func<AppState, AutoEqController, MainWindow, Task> steps) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-ask-");
        _folder = folder.FullName;
        try
        {
            var state = new AppState { OnlineLookup = false };
            using var controller = Controller(state);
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

    private AutoEqController Controller(AppState state)
    {
        var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), _folder)
        {
            WatchingOutputForTesting = true,
            IgnoresRealCallsForTesting = true,
            EarForTesting = (_, _, report, _) =>
            {
                _ears.Add(new Ear(report));
                return _ears[^1];
            },
        };
        controller.Apo.UseConfigDirForTesting(_folder);
        controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Test", OutputStatus.Registered));
        return controller;
    }

    private string Written => File.ReadAllText(Path.Combine(_folder, ApoConfig.PresetFileName));
    private double Preamp => double.Parse(Regex.Match(Written, "Preamp: (-?[0-9.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

    private static void Play(AutoEqController controller, string title = "Paper Lanterns", Genre? genre = Genre.Rock, bool find = true)
    {
        controller.OnMediaChangedForTesting(new TrackInfo(title, "The Night Trams", ""), true, "Spotify");
        if (find) Find(controller, title, genre);
    }

    private static void Find(AutoEqController controller, string title, Genre? genre) => controller.CompleteGenreLookup(
        new TrackInfo(title, "The Night Trams", ""), new GenreResult(genre, genre is null ? [] : [new GenreTag(genre.ToString()!)]));

    private async Task Hear(double seconds, SongReading? reading = null)
    {
        _ears[^1].Report(new SongMonitor.Report(seconds, reading, 0));
        await TestDialog.Idle();
    }

    /// <summary>Opens Sound Assistant as the user does, runs the steps and closes it.</summary>
    private static async Task Assistant(MainWindow window, Func<AssistantWindow, Task> steps)
    {
        Task? running = null;
        _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var dialog = window.OwnedWindows.OfType<AssistantWindow>().Single();
            running = Drive();

            async Task Drive()
            {
                try
                {
                    await TestDialog.Until(() => dialog.IsLoaded, "the assistant");
                    await TestDialog.Idle();
                    await steps(dialog);
                }
                finally
                {
                    if (dialog.IsVisible) dialog.Close();
                }
            }
        });
        TestDialog.Invoke(window.AssistantButton); // Until it closes.
        await TestDialog.Until(() => running is not null, "the steps");
        await running!;
        await TestDialog.Idle();
    }

    private static async Task Click(Button button)
    {
        Assert.True(button is { IsVisible: true, IsEnabled: true }, button.Name);
        TestDialog.Invoke(button);
        await TestDialog.Idle();
    }

    private static async Task Say(AssistantWindow assistant, string words)
    {
        assistant.Request.Text = words;
        await Click(assistant.SendButton);
        await Task.Delay(150); // Other requests are worked out on another thread.
        await TestDialog.Idle();
    }

    private static string[] Lines(Panel panel) => [.. TestDialog.Descendants(panel).OfType<TextBlock>().Select(t => t.Text)];

    [Fact]
    public Task Explains_the_song_and_changes_only_that_one() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Task.Delay(300);
        var (plain, volume) = (Written, Preamp);
        Assert.DoesNotContain("Filter:", plain);

        await Assistant(window, async a =>
        {
            Assert.True(a.Moments.IsVisible);
            Assert.False(a.Context.IsVisible);
            Assert.Equal("Ask about Paper Lanterns", a.QuestionsTitle.Text);
            await Click(a.BoomyButton);
            Assert.True(a.Answer.IsVisible);
            Assert.False(a.Heading.IsVisible);
            Assert.Equal("“Why does this sound boomy?”", a.Asked.Text);
            Assert.Equal("The song is heavy on bass, and the preset adds more", a.Headline.Text);
            Assert.Contains("Its bass is 3 dB above the usual range for rock, strongest near 90 Hz.", Lines(a.Reasons));
            Assert.Equal("Paper Lanterns, Rock", a.Context.Text);
            Assert.Equal("Same loudness", a.SongNotice.Text);
            Assert.Contains("Filter: ON PK Fc 90.0 Hz Gain -3.2 dB Q 1.40", Written);
            Assert.True(Preamp <= volume);
            var after = Preamp;
            await Click(a.SongBefore);
            Assert.DoesNotContain("Filter:", Written);
            Assert.True(Preamp < after); // Before has more bass, so it's the one that goes down.

            a.SongStrength.Value = 50;
            await Click(a.SongAfter);
            Assert.Contains("Gain -1.6 dB Q 1.40", Written);
            a.SongStrength.Value = 100;

            Assert.False(a.FiltersPanel.IsVisible);
            await Click(a.FiltersToggle);
            Assert.Equal("Hide the filters", a.FiltersToggleText.Text);
            Assert.Contains("−3.2 dB", Lines(a.FilterRows));
            Assert.EndsWith(", the same as now. Copying includes the Rock preset.", a.PreampText.Text);
            string? copied = null;
            a.SetClipboard = text => copied = text;
            await Click(a.CopyButton);
            Assert.Equal("Copied", a.CopyButton.Content);
            Assert.StartsWith("# From AutoEqualizer: Paper Lanterns, Rock preset", copied);
            Assert.Contains(FormattableString.Invariant($"Preamp: {volume:0.0} dB"), copied);
            Assert.Contains("GraphicEQ: 31 3.0; 62 4.0;", copied);
            Assert.Equal(2, Regex.Count(copied!, "Filter: ON PK"));

            await Click(a.KeepButton);
            Assert.Equal("Undo", a.KeepButton.Content);
            Assert.Equal("In use. It will start this way next time you play Paper Lanterns.", a.KeepText.Text);
        });
        Assert.Contains("Gain -3.2 dB", Written);
        Assert.Equal(volume, Preamp); // Nothing else gets louder.
        Assert.Equal("Less boom, for this song", state.SongLabel);
        Assert.Contains(controller.Layers(), l => l.Kind == SoundLayerKind.SongFix);
        Assert.True(window.EaseLegend.IsVisible);
        Assert.Equal("Changed for this song", window.EaseName.Text);

        Play(controller, "Another song", find: false);
        await Task.Delay(300);
        Assert.Contains("Filter:", Written); // One change of sound instead of two.
        Assert.True(state.FixIsPrevious);
        Find(controller, "Another song", Genre.Rock);
        await Task.Delay(300);
        Assert.Equal(plain, Written);
        Play(controller);
        await Task.Delay(300);
        Assert.Contains("Gain -3.2 dB", Written);

        // After closing the app, it's still there for this song.
        var later = new AppState { OnlineLookup = false, ListenToSongs = true, ApoState = ApoState.Ready };
        using (var again = Controller(later))
        {
            Play(again);
            Assert.Equal("Less boom", later.Fix?.Label);
        }
        Assert.Equal(plain, Written); // An app that isn't running leaves the plain preset.
    });

    [Fact]
    public Task Undo_and_editing_take_the_change_away() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Task.Delay(300);
        var plain = Written;
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Say(a, "a bit less bass");
            await Click(a.KeepButton);
        });
        Assert.Contains("Gain -4.3 dB", Written);

        state.PreviewGains = state.Gains; // The editor plays what it shows.
        controller.ApplyNowForTest();
        Assert.DoesNotContain("Filter:", Written);
        state.PreviewGains = null;
        controller.ApplyNowForTest();
        Assert.Contains("Filter:", Written);
        state.Genre = Genre.Jazz; // It was made for the Rock preset.
        Assert.Null(state.Fix);
        state.Genre = Genre.Rock;
        Assert.NotNull(state.Fix);
        Assert.True(controller.SetBypass(true));
        Assert.DoesNotContain("Filter:", Written);
        Assert.True(controller.SetBypass(false));
        Assert.Contains("Filter:", Written);

        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            Assert.Equal("Undo", a.KeepButton.Content);
            Assert.Contains("Gain -4.3 dB", Written); // It starts from what is in use.
            await Click(a.KeepButton);
            Assert.Equal("Use for this song", a.KeepButton.Content);
            Assert.DoesNotContain("Filter:", Written);
        });
        Assert.Equal(plain, Written);
        Assert.Null(state.Fix);
        Assert.True(controller.ForgetSongs());
    });

    [Fact]
    public Task Two_ends_of_the_sound_can_change() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy with { Zones = [0, 5, 1.5, 0, 7.5, 0] });
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
            await Say(a, "Why does this sound harsh?");
            Assert.StartsWith("The song is strong in the upper mids", a.Headline.Text);
            Assert.Equal(4, Regex.Count(Written, "Filter:"));
            await Click(a.SongBefore);
            Assert.Equal(2, Regex.Count(Written, "Filter:")); // The other change was already there.
            await Click(a.KeepButton);
        });
        Assert.Equal("Less boom · Less harsh", state.Fix!.Label);
        Assert.Equal(4, Regex.Count(Written, "Filter:"));
        state.RememberSongs = false; // What came from the memory goes, what was just chosen stays while it plays.
        Assert.NotNull(state.Fix);
        Assert.True(controller.ForgetSongs());
        Assert.Null(state.Fix);
    });

    [Fact]
    public Task Follow_ups_move_the_change() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Assistant(window, async a =>
        {
            await Say(a, "It sounds boomy");
            Assert.Equal("", a.Request.Text);
            Assert.Equal("Adjust it, like “a bit less bass”", a.Hint.Text);
            await Say(a, "A bit less bass");
            Assert.Equal("Took a bit more off the bass", a.Headline.Text);
            Assert.Equal("“A bit less bass”", a.Asked.Text);
            Assert.Contains("Gain -4.3 dB", Written);
            await Say(a, "keep more punch");
            await Say(a, "bring some bass back");
            Assert.Equal("Brought some bass back", a.Headline.Text);
            Assert.Contains("Gain -2.1 dB", Written);
            await Say(a, "a bit less");
            Assert.Contains("“a bit less bass”", a.Message.Text);
            Assert.Contains("Gain -2.1 dB", Written); // It asks instead of guessing.
            for (var i = 0; i < 4; i++) await Say(a, "less bass");
            Assert.StartsWith("That’s the most", a.Message.Text);
            Assert.All(Regex.Matches(Written, "Gain -([0-9.]+)").Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)),
                db => Assert.InRange(db, 0, SongFix.MaxCut));

            await Say(a, "clearer vocals"); // Something else.
            await TestDialog.Until(() => a.Found.IsVisible, "the suggestion");
            Assert.False(a.Answer.IsVisible);
            Assert.DoesNotContain("Filter:", Written);
            await Say(a, "like a rainy tuesday");
            await TestDialog.Until(() => a.Start.IsVisible, "the start");
            Assert.Contains("why does this sound boomy", a.Message.Text);
        });
        Assert.Null(state.Fix); // Nothing was kept.
        Assert.DoesNotContain("Filter:", Written);
    });

    [Fact]
    public Task A_song_that_isnt_the_cause_changes_nothing_by_itself() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Usual);
        await Task.Delay(300);
        var plain = Written;
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            Assert.Equal("The bass in this song is normal for rock", a.Headline.Text);
            Assert.False(a.FixPanel.IsVisible);
            Assert.True(a.TuneButton.IsVisible);
            Assert.Equal(plain, Written);
            await Click(a.TryLessButton);
            Assert.Equal("A bit less bass, on top of the preset", a.Headline.Text);
            Assert.Contains("Gain -2.0 dB", Written);
        });
    });

    [Fact]
    public Task Turns_on_waits_and_answers_by_itself() => Run(async (state, controller, window) =>
    {
        Play(controller, find: false);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            Assert.StartsWith("To answer that", a.WaitingTitle.Text);
            Assert.Empty(_ears);
            await Click(a.NotNowButton);
            Assert.True(a.Start.IsVisible);
            Assert.False(state.ListenToSongs);
            await Click(a.BoomyButton);
            await Click(a.TurnOnButton);
            Assert.True(state.ListenToSongs);
            Assert.Equal("Still listening to this song", a.WaitingTitle.Text);
            Assert.False(a.TurnOnButton.IsVisible);
            Find(controller, "Paper Lanterns", Genre.Rock);
            await Hear(23.4);
            Assert.Equal("23 of 60 seconds", a.HeardText.Text);
            Assert.Contains("other rock songs", a.WaitingText.Text);
            await Hear(61, Heavy);
            Assert.True(a.Answer.IsVisible);
            Assert.Equal("“Why does this sound boomy?”", a.Asked.Text);
            Assert.Contains("Filter:", Written);
        });
    });

    [Fact]
    public Task Waits_for_the_genre_even_if_the_song_is_known() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        Play(controller, "Another song");
        Play(controller, find: false);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            Assert.True(a.Waiting.IsVisible);
            Find(controller, "Paper Lanterns", null);
            await TestDialog.Idle();
            Assert.Equal("The song is heavy on bass", a.Headline.Text); // Without a genre, against typical music.
            Assert.Contains("Its bass is 5 dB above typical music, strongest near 90 Hz.", Lines(a.Reasons));
        });
    });

    [Fact]
    public Task Another_song_takes_the_answer_away() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            Assert.Contains("Filter:", Written);
            Play(controller, "Another song");
            await TestDialog.Idle();
            Assert.True(a.Start.IsVisible);
            Assert.Equal("The song changed. Ask again about Another song.", a.Message.Text);
            Assert.Equal("Ask about Another song", a.QuestionsTitle.Text);
            Assert.DoesNotContain("Filter:", Written);
            await Click(a.HarshButton);
            Assert.True(a.Waiting.IsVisible);
            controller.OnMediaChangedForTesting(null, false, "");
            await TestDialog.Idle();
            Assert.False(a.Questions.IsVisible);
            await Say(a, "why does this sound boomy");
            Assert.Equal("Nothing is playing", a.WaitingTitle.Text);
        });
        Assert.Null(state.Fix);
    });

    [Fact]
    public Task An_eased_song_isnt_asked_to_give_the_same_twice() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        Assert.Equal(FitKind.Offer, state.Fit.Kind);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
        });
        Assert.Equal(FitKind.Changed, state.Fit.Kind); // Easing isn't offered on top.
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
        });
        controller.AnswerOffer(EaseChoice.Ease);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            Assert.Contains(Lines(a.Reasons), l => l.EndsWith("It’s already eased for this song."));
            Assert.DoesNotContain("Gain -3.2 dB", Written);
        });
    });

    [Fact]
    public Task The_change_survives_a_session_and_its_comparison() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
        });
        var volume = Preamp;
        await Assistant(window, async a =>
        {
            await Say(a, "more treble");
            await TestDialog.Until(() => a.Found.IsVisible, "the suggestion");
            await Click(a.Before);
            Assert.Contains("Filter:", Written);
            Assert.Equal(volume, Preamp, 1);
        });
        controller.StartSession(new SoundSession("more treble", SoundAssistant.Suggest("more treble")!, 1));
        await Task.Delay(300);
        Assert.Contains("Filter:", Written);
        Assert.Contains("16000 4.0", Written);
        Assert.Equal([SoundLayerKind.Session, SoundLayerKind.SongFix], controller.Layers().TakeLast(2).Select(l => l.Kind));
    });

    private static void Look(FrameworkElement view, string name)
    {
        view.UpdateLayout();
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        picture.Render(view);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(picture) } };
        Directory.CreateDirectory(@"C:\look");
        using var file = File.Create($@"C:\look\{name}.png");
        png.Save(file);
    }

    [Fact]
    public Task Look_at_everything() => Run(async (state, controller, window) =>
    {
        Play(controller);
        await Assistant(window, async a =>
        {
            async Task Shot(string name) { await Task.Delay(500); Look((FrameworkElement)a.Content, name); }
            await Task.Delay(2500);
            await Shot("a-start");
            await Click(a.BoomyButton); await Shot("b-off");
            await Click(a.TurnOnButton); await Hear(23); await Shot("c-early");
            await Hear(61, Heavy); await Shot("d-answer");
            await Click(a.FiltersToggle); await Say(a, "a bit less bass"); await Say(a, "more"); await Shot("e-filters");
            await Click(a.KeepButton); await Shot("f-kept");
        });
        await Task.Delay(400); Look((FrameworkElement)window.Content, "h-main");
        TestDialog.Invoke(window.EarChip); await Task.Delay(600); Look((FrameworkElement)window.Content, "i-song");
        Play(controller, "Another song"); await Hear(61, Usual);
        await Assistant(window, async a => { await Click(a.BoomyButton); await Task.Delay(500); Look((FrameworkElement)a.Content, "g-normal"); });
    });
}

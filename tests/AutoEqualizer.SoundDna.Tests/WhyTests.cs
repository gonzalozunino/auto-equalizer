using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;
using AutoEqualizer.Why;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>The view that explains why the playing song sounds the way it does.</summary>
[Collection(WpfCollection.Name)]
public class WhyTests(WpfThread wpf)
{
    private static SoundSession Dinner => new("Dinner with friends, keep it soft", SoundAssistant.Suggest("Dinner with friends")!, 1);

    private Task Run(Func<AppState, AutoEqController, MainWindow, Task> steps, double width = 800, double height = 800) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-why-");
        try
        {
            var state = new AppState { HasTrack = true, TrackTitle = "Paper Lanterns", Artist = "The Night Trams", Genre = Genre.Rock, DetectedGenre = Genre.Rock };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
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

    private static Button[] Lines(MainWindow window) => [.. window.WhyPanel.Lines.Children.Cast<Button>()];
    private static string Name(UIElement line) => AutomationProperties.GetName(line);

    private static async Task Open(MainWindow window, int lines)
    {
        TestDialog.Invoke(window.SongButton);
        await TestDialog.Until(() => Lines(window).Length == lines, $"{lines} lines");
        await TestDialog.Idle();
    }

    [Fact]
    public Task The_song_opens_and_closes_it() => Run(async (state, controller, window) =>
    {
        controller.StartSession(Dinner);
        Assert.Equal(window.Foreground.ToString(), window.SongButton.Foreground.ToString()); // Buttons are black on their own.
        await Open(window, 3);
        Assert.True(window.WhyPanel.IsVisible);
        Assert.False(window.BrowsePanel.IsVisible);
        Assert.True(window.WhyLegend.IsVisible);
        Assert.False(window.SessionLegend.IsVisible);
        Assert.Equal("Rock preset. Genre found on iTunes. More bass · More treble", Name(Lines(window)[0]));
        Assert.Equal("Your session. Dinner with friends, keep it soft. Softer vocals · Softer highs", Name(Lines(window)[1]));
        Assert.StartsWith("What you hear.", Name(Lines(window)[2]));
        await TestDialog.Until(() => window.WhyAfter.Text == "What you hear", "the result in the graph");
        Assert.Equal("Original", window.WhyBefore.Text);
        Assert.Equal(state.SessionGains, window.MainEq.Explained!.After);

        TestDialog.Invoke(window.WhyPanel.DoneButton);
        await TestDialog.Idle();
        Assert.False(window.WhyPanel.IsVisible);
        Assert.True(window.BrowsePanel.IsVisible);
        Assert.True(window.SessionLegend.IsVisible);
        Assert.Null(window.MainEq.Explained);
        Assert.Equal(state.SessionGains, window.MainEq.OutputGains);

        await Open(window, 3);
        TestDialog.Invoke(window.SongButton); // The song closes it too, even while its lines are still coming.
        await TestDialog.Settle();
        Assert.False(window.WhyPanel.IsOpen);
        Assert.Null(window.MainEq.Explained);
    });

    [Fact]
    public Task It_opens_line_by_line() => Run(async (_, controller, window) =>
    {
        var animates = WhyPanel.Animates;
        WhyPanel.Animates = () => true;
        try
        {
            controller.StartSession(Dinner);
            TestDialog.Invoke(window.SongButton);
            await TestDialog.Idle();
            Assert.Single(Lines(window));
            var graph = window.MainEq.ActualHeight;
            Assert.Equal("Rock preset", window.WhyAfter.Text);
            await TestDialog.Until(() => Lines(window).Length == 2, "the session");
            Assert.Equal("With your session", window.WhyAfter.Text);
            await TestDialog.Until(() => Lines(window).Length == 3, "the result");
            await TestDialog.Idle();
            Assert.Equal(graph, window.MainEq.ActualHeight); // It doesn't jump with each line.
            Assert.Equal("What you hear", window.WhyAfter.Text);
            TestDialog.Invoke(window.SongButton);
            await TestDialog.Idle();

            TestDialog.Invoke(window.SongButton); // Clicking a line doesn't wait for the rest.
            await TestDialog.Idle();
            TestDialog.Invoke(Lines(window)[0]);
            await TestDialog.Idle();
            Assert.Equal(3, Lines(window).Length);
            Assert.Equal("Rock preset", window.WhyAfter.Text);
            TestDialog.Invoke(window.SongButton);

            TestDialog.Invoke(window.SongButton); // Closed halfway, nothing else comes.
            TestDialog.Invoke(window.SongButton);
            await Task.Delay(WhyPanel.StepTime * 1.5);
            Assert.False(window.WhyPanel.IsOpen);
            Assert.Null(window.MainEq.Explained);
        }
        finally { WhyPanel.Animates = animates; }
    });

    [Fact]
    public Task A_genre_alone_is_one_line_and_a_note() => Run(async (_, _, window) =>
    {
        await Open(window, 1);
        Assert.True(window.WhyPanel.Note.IsVisible);
        Assert.Equal("Rock preset", window.WhyAfter.Text);
        Assert.Equal("Original", window.WhyBefore.Text);
    });

    [Fact]
    public Task A_chosen_line_stays_in_the_graph_when_the_genre_changes() => Run(async (state, controller, window) =>
    {
        controller.StartSession(Dinner);
        await Open(window, 3);
        TestDialog.Invoke(Lines(window)[1]);
        await TestDialog.Idle();
        Assert.Equal("With your session", window.WhyAfter.Text);
        Assert.Equal("Before", window.WhyBefore.Text);
        Assert.True(window.MainEq.Explained!.ShowChange);

        state.Genre = Genre.Jazz;
        await TestDialog.Idle();
        Assert.StartsWith("Jazz preset.", Name(Lines(window)[0]));
        Assert.Equal("With your session", window.WhyAfter.Text);
        Assert.Equal(state.Gains, window.MainEq.Explained!.Before);
        Assert.Equal(state.SessionGains, window.MainEq.Explained!.After);

        TestDialog.Invoke(window.EndSessionButton);
        await TestDialog.Until(() => Lines(window).Length == 1, "only the preset");
        Assert.Equal("Jazz preset", window.WhyAfter.Text);
    });

    [Fact]
    public Task Settings_and_the_editor_take_its_place() => Run(async (state, _, window) =>
    {
        await Open(window, 1);
        TestDialog.Invoke(window.SettingsButton);
        await TestDialog.Idle();
        Assert.False(window.WhyPanel.IsVisible);
        Assert.True(window.SettingsPanel.IsVisible);
        Assert.False(window.BrowsePanel.IsVisible);

        await Open(window, 1);
        Assert.False(window.SettingsPanel.IsVisible);
        TestDialog.Invoke(window.WhyPanel.DoneButton);
        var edit = TestDialog.Descendants(window.PresetGrid).OfType<Button>().First(b => Name(b) == "Edit Rock");
        TestDialog.Invoke(edit);
        await TestDialog.Idle();
        Assert.False(window.SongButton.IsEnabled); // The graph belongs to the editor.
        state.PreviewGains = null;
    });

    [Fact]
    public Task Nothing_to_explain_without_a_song() => Run(async (state, _, window) =>
    {
        state.HasTrack = false;
        await TestDialog.Idle();
        Assert.False(window.SongButton.IsEnabled);
        Assert.False(window.SongArrow.IsVisible);
    });

    [Fact]
    public Task Reasons_for_the_preset() => Run((state, controller, _) =>
    {
        Assert.Equal("Genre found on iTunes", controller.PresetReason);
        Assert.True(controller.SaveGenrePreset(Genre.Rock, new double[10]));
        Assert.Equal("Genre found on iTunes, with your edits", controller.PresetReason);
        state.GenreNotFound = true;
        state.ActiveCustom = state.Customs.First(p => p.IsDefault);
        Assert.Equal("No genre found on iTunes", controller.PresetReason);
        state.OnlineLookup = true;
        controller.CompleteGenreLookup(new TrackInfo("Low Tide", "Marlow Kane"), new GenreResult(null, [], Failed: true));
        Assert.Equal("Couldn't reach iTunes", controller.PresetReason);
        Assert.StartsWith("Couldn't reach iTunes", state.Status);
        Assert.StartsWith("Couldn't reach iTunes", state.NotFoundText);
        controller.CompleteGenreLookup(new TrackInfo("Low Tide", "Marlow Kane"), new GenreResult(null, []));
        Assert.Equal("No genre found on iTunes", controller.PresetReason);
        Assert.StartsWith("Genre not found", state.NotFoundText);
        controller.PickGenre(Genre.Jazz);
        Assert.Equal("Picked by you. Auto is off", controller.PresetReason);
        return Task.CompletedTask;
    });

    [Fact]
    public void Names_the_output_the_volume_and_the_intensity()
    {
        double[] flat = new double[10], bass = [2, 2, 1, 0, 0, 0, 0, 0, 0, 0];
        var state = new AppState
        {
            Output = new OutputDevice(Guid.NewGuid(), "EMBERTON II", OutputStatus.Registered), ProfileIntensity = 0.8,
            Session = Dinner with { Intensity = 0.5 },
        };
        var rows = WhyRow.From([new(SoundLayerKind.Preset, flat, flat), new(SoundLayerKind.MySound, flat, bass),
            new(SoundLayerKind.LowVolume, bass, bass), new(SoundLayerKind.Session, bass, bass)], state, "", 0.35);
        Assert.Equal(["", "Your profile for EMBERTON II, at 80%", "Windows volume is at 35%",
            "Dinner with friends, keep it soft, at 50%", "Everything above, added up"], rows.Select(r => r.Why));
        Assert.Equal("More bass", rows[^1].Effect);
    }

    [Fact]
    public void Call_and_spoken_modes_explain_their_context()
    {
        double[] flat = new double[10];
        var callState = new AppState
        {
            AudioContext = new AudioContext(AudioContextKind.Call, "Call", "Microsoft Teams is using your microphone"),
        };
        var callRows = WhyRow.From([new(SoundLayerKind.Preset, flat, flat)], callState, callState.AudioContextDetail, 1);
        Assert.Single(callRows);
        Assert.Equal("EQ paused for call", callRows[0].Name);
        Assert.Equal("Microsoft Teams is using your microphone", callRows[0].Why);
        Assert.Equal("No change", callRows[0].Effect);

        var spokenState = new AppState
        {
            AudioContext = new AudioContext(AudioContextKind.Spoken, "Podcast", "Podcast detected"),
        };
        var spokenRows = WhyRow.From([new(SoundLayerKind.Preset, flat, VoiceMode.VoicePreset.Gains)], spokenState, spokenState.AudioContextDetail, 1);
        Assert.Single(spokenRows);
        Assert.Equal("Voice clarity", spokenRows[0].Name);
        Assert.Equal("Podcast detected", spokenRows[0].Why);
    }

    [Theory]
    [InlineData(800, 800)]
    [InlineData(680, 640)]
    [InlineData(1400, 900)]
    public Task Lines_fit_or_scroll(double width, double height) => Run(async (_, controller, window) =>
    {
        controller.StartSession(Dinner);
        await Open(window, 3);
        var panel = window.WhyPanel;
        var bottom = panel.TranslatePoint(new Point(0, panel.ActualHeight), window.Body).Y;
        Assert.True(bottom <= window.Body.ActualHeight + 0.5, $"The panel ends at {bottom} of {window.Body.ActualHeight}.");
        Assert.True(window.MainEq.ActualHeight > 60);
        foreach (var line in Lines(window))
        {
            Assert.True(line.ActualWidth <= panel.ActualWidth);
            Assert.Equal(60, line.ActualHeight, 1);
        }
    }, width, height);
}

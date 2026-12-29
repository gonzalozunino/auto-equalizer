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
public class PR32ReviewTests(WpfThread wpf)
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
    public Task FollowUpAfterKeepCanBeSaved() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
            await Say(a, "a bit less bass");
            Assert.Contains("Gain -4.3 dB", Written);
            Assert.Equal("Use for this song", a.KeepButton.Content);
            await Click(a.KeepButton);
        });
        Assert.Contains("Gain -4.3 dB", Written);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SessionPreviewUsesCurrentFix(bool keep) => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        if (!keep) await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
        });
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
            Assert.Equal(keep, state.Fix != null);
            await Say(a, "more treble");
            await TestDialog.Until(() => a.Found.IsVisible, "the suggestion");
            await Click(a.Before);
            Assert.Equal(keep, Written.Contains("Filter: ON PK"));
        });
    });

    [Fact]
    public Task RememberPerPreset() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        foreach (var genre in new[]{ Genre.Rock, Genre.Metal })
        {
            controller.PickGenre(genre);
            await Assistant(window, async a =>
            {
                await Click(a.BoomyButton);
                await Click(a.KeepButton);
            });
            Assert.NotNull(state.Fix);
        }
        controller.PickGenre(Genre.Rock);
        Assert.NotNull(state.Fix);
    });

    [Fact]
    public Task MemoryOffDoesNotPromiseFuturePlayback() => Run(async (state, controller, window) =>
    {
        state.RememberSongs = false;
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
        });
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            Assert.DoesNotContain("next time", a.KeepText.Text);
        });
    });

    [Fact]
    public Task NextSongCannotInheritPreviousSongFiltersDuringSessionPreview() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
        });
        await Assistant(window, async a =>
        {
            await Say(a, "more treble");
            await TestDialog.Until(() => a.Found.IsVisible, "the suggestion");
            await Click(a.After);
            Assert.Contains("Filter: ON PK", Written);
            Play(controller, "New song", Genre.Rock);
            await Task.Delay(400);
            Assert.Null(state.Fix);
            Assert.DoesNotContain("Filter: ON PK", Written);
        });
    });

    [Fact]
    public Task PreviewUncommittedSongFixRestoresOnClose() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            Assert.Contains("Filter: ON PK", Written);
        });
        Assert.Null(state.Fix);
        Assert.DoesNotContain("Filter: ON PK", Written);
    });

    [Fact]
    public Task KeptFilterSurvivesBypassAndDoesNotLeakToNextSong() => Run(async (state, controller, window) =>
    {
        state.ListenToSongs = true;
        Play(controller);
        await Hear(61, Heavy);
        await Assistant(window, async a =>
        {
            await Click(a.BoomyButton);
            await Click(a.KeepButton);
        });
        Assert.True(controller.SetBypass(true));
        Assert.DoesNotContain("Filter: ON PK", Written);
        Assert.True(controller.SetBypass(false));
        Assert.Contains("Filter: ON PK", Written);
        Play(controller, "Other song");
        await Task.Delay(400);
        Assert.DoesNotContain("Filter: ON PK", Written);
    });
}

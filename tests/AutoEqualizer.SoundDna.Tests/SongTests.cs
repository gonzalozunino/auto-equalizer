using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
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
                EarForTesting = (player, listener, report, failed) =>
                {
                    var ear = new Ear { Player = player, Listener = listener, Report = report, Failed = failed };
                    _ears.Add(ear);
                    return ear;
                },
            };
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

    private static void Play(AppState state, AutoEqController controller, string title = "Paper Lanterns", bool playing = true)
    {
        controller.OnMediaChangedForTesting(new TrackInfo(title, "The Night Trams", ""), playing, "Spotify");
        state.GenreNotFound = false; // The chip gives way to that message.
    }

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
        Assert.True(window.WhyPanel.Song.RetryButton.IsVisible);
        await Hear(1); // The sound came back.
        Assert.Equal(EarStatus.Listening, state.Ear.Status);

        _ears[^1].Failed();
        await TestDialog.Idle();
        Assert.Equal(EarStatus.CantHear, state.Ear.Status);
        TestDialog.Invoke(window.WhyPanel.Song.RetryButton);
        await TestDialog.Idle();
        Assert.Equal(2, _ears.Count);
        Assert.True(_ears[0].Closed);
        Assert.Equal(EarStatus.Listening, state.Ear.Status);
    });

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

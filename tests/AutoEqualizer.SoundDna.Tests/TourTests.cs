using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class TourTests(WpfThread wpf)
{
    private Task Run(string? seen, Func<MainWindow, Settings, Task> steps, int width = 800, int height = 800,
        Version? build = null, MainWindow.TourGroup[]? catalog = null) =>
        wpf.Run(async () =>
        {
            var folder = Directory.CreateTempSubdirectory("ae-tour-");
            try
            {
                var state = new AppState { Genre = Genre.Rock };
                var settings = new Settings { LastTourVersion = seen };
                using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, settings, folder.FullName);
                var window = new MainWindow(state, controller) { Width = width, Height = height, AllowClose = true, ShowInTaskbar = false };
                int saves = 0;
                window.ScheduleTour(settings, () => saves++, build ?? new Version(0, 4, 0), catalog);
                try
                {
                    Assert.False(window.Tour.IsVisible);
                    window.Show();
                    await TestDialog.Idle();
                    await steps(window, settings);
                    Assert.Equal(Genre.Rock, state.Genre);
                    Assert.Null(state.Session);
                    Assert.Null(state.PreviewGains);
                    Assert.Equal(seen != settings.LastTourVersion ? 1 : 0, saves);
                }
                finally { window.Close(); }
            }
            finally { folder.Delete(true); }
        });

    private static async Task Click(UIElement control)
    {
        TestDialog.Invoke(control);
        await TestDialog.Idle();
    }

    private static async Task CheckStep(MainWindow window, int index, int total)
    {
        var tour = window.Tour;
        await TestDialog.Until(() => tour.IsVisible && tour.Count.Text == $"{index} of {total}", "tour step");
        await TestDialog.Idle();
        var cutout = (RectangleGeometry)tour.Ring.Data;
        await TestDialog.Until(() => cutout.Rect == (Rect)cutout.GetAnimationBaseValue(RectangleGeometry.RectProperty)
            && tour.Card.RenderTransform.Value.IsIdentity && tour.Card.Opacity == 1, "tour animation");
        await TestDialog.Idle();
        var card = tour.Card.TransformToVisual(tour).TransformBounds(new Rect(tour.Card.RenderSize));
        var ring = tour.Ring.Data.Bounds;
        Assert.True(new Rect(tour.RenderSize).Contains(card), $"Clipped card {card} at step {index}");
        Assert.False(ring.IsEmpty);
        Assert.False(card.IntersectsWith(ring), $"Card {card} hides {ring} at step {index} of {total}");
        if (Environment.GetEnvironmentVariable("AE_TOUR_SHOTS") is string dir)
        {
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight,
                96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(window);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(dir, $"{window.Width}-{total}-{index}.png"));
            encoder.Save(file);
        }
    }

    [Theory]
    [InlineData(800,800)]
    [InlineData(680,640)]
    [InlineData(1600,900)]
    public Task First_run_then_replay_both_tours(int width, int height) => Run("", async (window, settings) =>
    {
        var tour = window.Tour;
        for (int i = 1; i <= 6; i++)
        {
            await CheckStep(window, i, 6);
            if (i == 3)
            {
                Assert.True(window.ScopeSong.IsVisible);
                CheckMenu(window);
            }
            if (i == 6) Assert.True(window.SettingsPanel.IsVisible);
            await Click(tour.Next);
        }
        Assert.NotNull(window.GenreMenu.Child);
        Assert.True(window.BrowsePanel.IsVisible);
        Assert.False(tour.IsVisible);
        Assert.Equal("0.4.0", settings.LastTourVersion);
        await Click(window.SettingsButton);
        await Click(window.ReplayNews);
        for (int i = 1; i <= 5; i++)
        {
            await CheckStep(window, i, 5);
            if (i == 5) Assert.True(window.WhyPanel.IsOpen);
            await Click(tour.Next);
        }
        Assert.True(window.SettingsPanel.IsVisible);
        Assert.False(window.WhyPanel.IsOpen);
        await Click(window.ReplayTour);
        await Click(tour.Next);
        await Click(tour.Back);
        Assert.Equal("1 of 6", tour.Count.Text);
        await Click(tour.Back);
        Assert.True(window.SettingsPanel.IsVisible);
        Assert.False(tour.IsVisible);
    }, width, height);

    [Theory]
    [InlineData(null)]
    [InlineData("0.3.0")]
    public Task Upgrade_shows_only_news_and_escape_dismisses(string? seen) => Run(seen, async (window, settings) =>
    {
        await CheckStep(window, 1, 5);
        Assert.Contains("0.4.0", window.Tour.Label.Text);
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Assert.False(window.Tour.IsVisible);
        Assert.Equal("0.4.0", settings.LastTourVersion);
        window.Hide();
        window.Show();
        await TestDialog.Idle();
        Assert.False(window.Tour.IsVisible);
    });

    [Theory]
    [InlineData("0.4.0")]
    [InlineData("1.0.0")]
    public Task No_repeat_or_downgrade_prompt(string seen) => Run(seen, async (window, settings) =>
    {
        Assert.False(window.Tour.IsVisible);
        await Click(window.SettingsButton);
        await Click(window.ReplayTour);
        await Click(window.Tour.Dismiss);
        Assert.False(window.Tour.IsVisible);
        Assert.Equal(seen, settings.LastTourVersion);
    });

    [Fact]
    public Task Replay_returns_to_the_original_settings_search_after_showing_my_sound() => Run("0.4.0", async (window, _) =>
    {
        await Click(window.SettingsButton);
        window.SettingsSearch.Text = "quick start";
        Assert.True(window.ReplayTour.IsVisible);
        await Click(window.ReplayTour);
        for (int i = 1; i < 6; i++) await Click(window.Tour.Next);
        Assert.True(window.CalibrationRow.IsVisible);
        await Click(window.Tour.Dismiss);
        Assert.Equal("quick start", window.SettingsSearch.Text);
        Assert.True(window.ReplayTour.IsVisible);
        Assert.False(window.CalibrationRow.IsVisible);
    });

    [Fact]
    public Task Maintenance_upgrade_without_a_marker_keeps_manual_replay() => Run(null, async (window, settings) =>
    {
        Assert.False(window.Tour.IsVisible);
        await Click(window.SettingsButton);
        await Click(window.ReplayNews);
        await CheckStep(window, 1, 5);
        await Click(window.Tour.Back);
        Assert.True(window.SettingsPanel.IsVisible);
        Assert.Null(settings.LastTourVersion);
    }, build: new Version(0, 4, 1));

    [Theory]
    [InlineData("", 6)]
    [InlineData(null, 5)]
    public async Task Keyboard_navigation_and_restart(string? seen, int count)
    {
        string? saved = null;
        await Run(seen, async (window, settings) =>
        {
            async Task Press(Key key)
            {
                window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                await TestDialog.Idle();
            }
            await CheckStep(window, 1, count);
            await Press(Key.Right);
            await CheckStep(window, 2, count);
            await Press(Key.Left);
            await CheckStep(window, 1, count);
            await Press(Key.Escape);
            Assert.False(window.Tour.IsVisible);
            saved = settings.LastTourVersion;
            Assert.Equal("0.4.0", saved);
        });
        await Run(saved, (window, _) =>
        {
            Assert.False(window.Tour.IsVisible);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task News_follows_a_session_ending_and_an_output_change() => Run("0.4.0", async (window, _) =>
    {
        var state = (AppState)window.DataContext;
        state.HasTrack = true;
        state.TrackTitle = "Example";
        state.Session = new SoundSession("Dinner", SoundAssistant.Suggest("dinner with friends")!, 1);
        await Click(window.SettingsButton);
        await Click(window.ReplayNews);
        await Click(window.Tour.Next);
        Assert.True(window.SessionChip.IsVisible);
        await CheckStep(window, 2, 5);
        state.Session = null;
        await TestDialog.Idle();
        await CheckStep(window, 2, 5);
        Assert.True(window.Tour.Ring.Data.Bounds.Width >= window.NowPlayingCard.ActualWidth);
        state.ProfileIntensity = .8;
        state.ProfileEnabled = true;
        state.ApoState = ApoState.Ready;
        await Click(window.Tour.Next);
        Assert.True(window.DnaPlayback.IsVisible);
        await CheckStep(window, 3, 5);
        state.ProfileIntensity = null;
        await TestDialog.Idle();
        await CheckStep(window, 3, 5);
        Assert.True(window.CalibrationRow.IsVisible);
        await Click(window.Tour.Dismiss);
    });

    [Fact]
    public Task Hiding_during_the_menu_returns_its_content() => Run("", async (window, _) =>
    {
        await CheckStep(window, 1, 6);
        await Click(window.Tour.Next);
        await Click(window.Tour.Next);
        window.Hide();
        Assert.NotNull(window.GenreMenu.Child);
        window.Show();
        await TestDialog.Idle();
        Assert.False(window.Tour.IsVisible);
        Assert.True(window.BrowsePanel.IsVisible);
    });

    private static Rect Bounds(FrameworkElement target, MainWindow window) =>
        target.TransformToVisual(window.Tour).TransformBounds(new Rect(target.RenderSize));

    private static void CheckMenu(MainWindow window)
    {
        var pill = Bounds(window.GenrePill, window);
        var menu = Bounds((FrameworkElement)window.Tour.MenuSample.Content, window);
        Assert.InRange(Math.Abs(menu.Right - pill.Right), 0, 2);
        Assert.InRange(menu.Top - pill.Bottom, 2, 6);
    }

    [Fact]
    public Task Genre_preview_tracks_resizing_and_text_scaling() => Run("", async (window, _) =>
    {
        await Click(window.Tour.Next);
        await Click(window.Tour.Next);
        await CheckStep(window, 3, 6);
        window.Width = 1600;
        window.Height = 900;
        await TestDialog.Idle();
        await Task.Delay(300);
        CheckMenu(window);
        window.Body.LayoutTransform = new System.Windows.Media.ScaleTransform(1.25, 1.25);
        await TestDialog.Idle();
        await Task.Delay(300);
        CheckMenu(window);
        await Click(window.Tour.Dismiss);
    });

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, uint message, nint wParam, nint lParam);

    [Theory]
    [InlineData(null, 5)]
    [InlineData("", 6)]
    public Task Assistant_highlight_is_a_client_hit(string? seen, int count) => Run(seen, async (window, _) =>
    {
        if (count == 6)
            for (int i = 0; i < 4; i++) await Click(window.Tour.Next);
        await CheckStep(window, count == 6 ? 5 : 1, count);
        var ring = window.Tour.Ring.Data.Bounds;
        var point = new Point(ring.Left + ring.Width / 2, ring.Top + 12);
        Assert.Same(window.Tour.Ring, window.Tour.InputHitTest(point));
        var screen = window.Tour.PointToScreen(point);
        var packed = ((int)screen.X & 0xffff) | ((int)screen.Y << 16);
        const uint wmNcHitTest = 0x84;
        Assert.Equal((nint)1, SendMessage(new WindowInteropHelper(window).Handle, wmNcHitTest, 0, packed));
        Assert.True(System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(window.Tour.Dismiss));
        await Click(window.Tour.Dismiss);
    }, 680, 640);

    [Theory]
    [InlineData(680, 640)]
    [InlineData(800, 800)]
    public Task Learning_highlight_stays_inside_viewport(int width, int height) =>
        Run("0.4.0", async (window, _) =>
        {
            var state = (AppState)window.DataContext;
            await Click(window.SettingsButton);
            await Click(window.ReplayNews);
            state.ProfileIntensity = .8;
            state.ProfileEnabled = true;
            state.ApoState = ApoState.Ready;
            for (int i = 0; i < 3; i++) await Click(window.Tour.Next);
            window.LearningSection.MinHeight = 210;
            await CheckStep(window, 4, 5);
            Assert.True(window.LearningSection.IsVisible);
            Assert.Same(window.LearningSection, window.Tour.Target);
            var viewport = Bounds(window.SettingsScroll, window);
            viewport.Inflate(1, 1);
            Assert.True(viewport.Contains(window.Tour.Ring.Data.Bounds));
            window.Tour.Back.Focus();
            state.ProfileIntensity = .6;
            await TestDialog.Idle();
            Assert.True(window.Tour.Back.IsKeyboardFocused);
            await Click(window.Tour.Dismiss);
            state.ProfileIntensity = null;
        }, width, height);

    [Fact]
    public Task Pending_releases_keep_their_labels_in_both_directions() =>
        Run("0.4.0", async (window, settings) =>
        {
            await CheckStep(window, 1, 2);
            Assert.Contains("0.5.0", window.Tour.Label.Text);
            await Click(window.Tour.Next);
            Assert.Contains("0.6.0", window.Tour.Label.Text);
            await Click(window.Tour.Back);
            Assert.Contains("0.5.0", window.Tour.Label.Text);
            await Click(window.Tour.Dismiss);
            Assert.Equal("0.6.0", settings.LastTourVersion);
        }, build: new Version(0, 6, 0), catalog:
        [
            new(new Version(0, 5, 0), [new(MainWindow.Stop.Song, "A", "Song", "First")]),
            new(new Version(0, 6, 0), [new(MainWindow.Stop.Genre, "B", "Genre", "Second")])
        ]);

    [Theory]
    [InlineData("null", "")]
    [InlineData("{", "")]
    [InlineData("{}", null)]
    public void Distinguish_invalid_settings_from_existing_users(string json, string? marker)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            Assert.Equal(marker, Settings.Load(path).LastTourVersion);
        }
        finally { File.Delete(path); }
    }
}

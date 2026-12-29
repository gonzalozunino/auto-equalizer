using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class SettingsTests(WpfThread wpf)
{
    [Theory]
    [InlineData(680, 640)]
    [InlineData(800, 800)]
    [InlineData(1600, 900)]
    public Task Browse_filter_and_preview_without_changing_playback(int width, int height) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-settings-");
        try
        {
            var state = new AppState { Genre = Genre.Rock, ApoState = ApoState.Ready };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            controller.WatchingOutputForTesting = true;
            var window = new MainWindow(state, controller) { Width = width, Height = height, AllowClose = true, ShowInTaskbar = false };
            try
            {
                window.Show();
                await TestDialog.Idle();
                TestDialog.Invoke(window.SettingsButton);
                await TestDialog.Idle();
                controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "EMBERTON II", OutputStatus.Registered));
                Assert.True(window.SettingsPanel.IsVisible);
                Assert.False(window.Body.IsVisible);
                Assert.Equal("Playback", window.SettingsHeading.Text);
                for (int i = 0; i < window.SettingsNav.Items.Count; i++)
                {
                    window.SettingsNav.SelectedIndex = i;
                    await TestDialog.Idle();
                    Assert.Equal(((ListBoxItem)window.SettingsNav.Items[i]).Content, window.SettingsHeading.Text);
                    Assert.Equal(0, window.SettingsScroll.ScrollableWidth);
                    Snapshot(window, $"{window.Width}-{i}");
                }
                Assert.True(window.OverlayPreview.IsVisible);
                window.OpacitySlider.Value = .6;
                await TestDialog.Idle();
                Assert.Equal(.6, state.OverlayOpacity, 3);
                Assert.Equal(.6, window.OverlayPreview.Opacity, 3);
                window.SettingsSearch.Text = "genre cache";
                await TestDialog.Idle();
                Assert.True(window.AdvancedPlayback.IsExpanded);
                Assert.True(window.CacheHint.IsVisible);
                Assert.False(window.ReplayTour.IsVisible);
                window.SettingsSearch.Text = "calibrate";
                Assert.True(window.CalibrateButton.IsVisible);
                window.SettingsSearch.Text = "shortcut";
                await TestDialog.Idle();
                Assert.Equal(2, VisibleSwitches(window));
                window.SettingsSearch.Text = "smooth transitions";
                await TestDialog.Idle();
                Assert.Equal(1, VisibleSwitches(window));
                window.SettingsSearch.Text = "true 0 db";
                await TestDialog.Idle();
                Assert.True(window.AdvancedPlayback.IsExpanded);
                Assert.Equal(1, VisibleSwitches(window));
                controller.RemoveProfile(Guid.NewGuid());
                await TestDialog.Idle();
                Assert.StartsWith("Couldn't remove", state.Status);
                Assert.True(window.SettingsStatus.IsVisible);
                window.SettingsSearch.Text = "no matching setting";
                Assert.True(window.NoSettingsResults.IsVisible);
                window.SettingsNav.SelectedIndex = 1;
                Assert.Empty(window.SettingsSearch.Text);
                Assert.True(window.ComparisonToggle.IsVisible);
                Assert.False(window.NoSettingsResults.IsVisible);
                state.ApoState = ApoState.NotInstalled;
                Assert.True(window.ApoBanner.IsVisible);
                TestDialog.Invoke(window.SettingsButton);
                await TestDialog.Idle();
                Assert.True(window.Body.IsVisible);
                Assert.True(window.ApoBanner.IsVisible);
                Assert.Same(window.Body, window.ApoBanner.Parent);
                Assert.Equal(Genre.Rock, state.Genre);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    [Theory]
    [InlineData(800, 1)]
    [InlineData(1600, 2)]
    [InlineData(2560, 2)]
    public Task Uses_the_whole_width(int width, int columns) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-settings-");
        try
        {
            var state = new AppState { Genre = Genre.Rock };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            controller.WatchingOutputForTesting = true;
            var window = new MainWindow(state, controller) { Width = 800, Height = 800, AllowClose = true, ShowInTaskbar = false };
            try
            {
                window.Show();
                await TestDialog.Idle();
                TestDialog.Invoke(window.SettingsButton);
                await TestDialog.Idle();
                controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Speakers (EMBERTON II)", OutputStatus.Registered));
                // Windows doesn't let a window be larger than the screen, but a canvas lets its content be.
                var root = (FrameworkElement)window.Content;
                window.Content = null;
                (root.Width, root.Height) = (width, width / 2 + 100);
                window.Content = new Canvas { Children = { root } };
                await TestDialog.Idle();
                Assert.Equal("Speakers (EMBERTON II)", window.SettingsOutput.Text);
                for (var i = 0; i < window.SettingsNav.Items.Count; i++)
                {
                    window.SettingsNav.SelectedIndex = i;
                    await TestDialog.Idle();
                    Snapshot(root, $"wide-{width}-{i}");
                    Assert.InRange(window.SettingsOutput.ActualHeight, 10, 24); // One line.
                    var groups = window.SettingsGroups;
                    var places = Places(groups);
                    Assert.Equal(columns, places.Select(p => p.X).Distinct().Count());
                    Assert.All(places, p => Assert.True(p.X >= 0 && p.Right <= groups.ActualWidth + 0.5));
                    // It starts under the title and ends under Done.
                    Assert.InRange(window.SettingsNav.TranslatePoint(default, window.SettingsPanel).X, 0, 24);
                    Assert.InRange(window.SettingsPanel.ActualWidth - groups.TranslatePoint(new Point(places.Max(p => p.Right), 0), window.SettingsPanel).X, 19, 45);
                }
                window.SettingsNav.SelectedIndex = 0;
                await TestDialog.Idle();
                var before = Places(window.SettingsGroups).Select(p => p.X).ToArray();
                window.AdvancedPlayback.IsExpanded = true;
                await TestDialog.Idle();
                Assert.Equal(before, Places(window.SettingsGroups).Select(p => p.X)); // Nothing jumps to the other column.
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    private static List<Rect> Places(Panel groups) => groups.Children.Cast<FrameworkElement>().Where(c => c.IsVisible)
        .Select(c => new Rect(c.TranslatePoint(default, groups) - new Vector(c.Margin.Left, 0), new Size(c.ActualWidth, c.ActualHeight))).ToList();

    private static int VisibleSwitches(DependencyObject parent)
    {
        int count = parent is Wpf.Ui.Controls.ToggleSwitch { IsVisible: true } ? 1 : 0;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            count += VisibleSwitches(System.Windows.Media.VisualTreeHelper.GetChild(parent, i));
        return count;
    }

    private static void Snapshot(FrameworkElement window, string name)
    {
        if (Environment.GetEnvironmentVariable("AE_SETTINGS_SHOTS") is not string folder) return;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight,
            96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(folder, $"settings-{name}.png"));
        encoder.Save(output);
    }
}

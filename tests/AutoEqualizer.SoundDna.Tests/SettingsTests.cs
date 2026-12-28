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
                    Snapshot(window, i);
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

    private static int VisibleSwitches(DependencyObject parent)
    {
        int count = parent is Wpf.Ui.Controls.ToggleSwitch { IsVisible: true } ? 1 : 0;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            count += VisibleSwitches(System.Windows.Media.VisualTreeHelper.GetChild(parent, i));
        return count;
    }

    private static void Snapshot(MainWindow window, int index)
    {
        if (Environment.GetEnvironmentVariable("AE_SETTINGS_SHOTS") is not string folder) return;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight,
            96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(folder, $"settings-{window.Width}-{index}.png"));
        encoder.Save(output);
    }
}

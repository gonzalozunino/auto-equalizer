using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class ThemeTests(WpfThread wpf)
{
    [Fact]
    public void Settings_round_trip_theme_preferences_and_survive_unknown_enum_values()
    {
        var folder = Directory.CreateTempSubdirectory("ae-theme-settings-");
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            var saved = new Settings
            {
                AutoMode = false,
                OverlayOpacity = 0.75,
                Theme = VisualTheme.WarmSilver,
                Appearance = AppearanceMode.Light,
                AlbumTint = true,
                Motion = MotionMode.Reduced,
            };
            saved.Save(path);

            var loaded = Settings.Load(path);
            Assert.False(loaded.AutoMode);
            Assert.Equal(0.75, loaded.OverlayOpacity, 3);
            Assert.Equal(VisualTheme.WarmSilver, loaded.Theme);
            Assert.Equal(AppearanceMode.Light, loaded.Appearance);
            Assert.True(loaded.AlbumTint);
            Assert.Equal(MotionMode.Reduced, loaded.Motion);

            // Unknown enum values from a newer version or manual edit must not discard other preferences.
            File.WriteAllText(path, """
                {
                  "AutoMode": false,
                  "OverlayOpacity": 0.65,
                  "Theme": "FutureTheme",
                  "Appearance": "SolarAuto",
                  "AlbumTint": true,
                  "Motion": "Hyper"
                }
                """);
            var fallback = Settings.Load(path);
            Assert.False(fallback.AutoMode);
            Assert.Equal(0.65, fallback.OverlayOpacity, 3);
            Assert.True(fallback.AlbumTint);
            Assert.Equal(VisualTheme.Graphite, fallback.Theme);
            Assert.Equal(AppearanceMode.System, fallback.Appearance);
            Assert.Equal(MotionMode.Full, fallback.Motion);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public Task ThemeManager_applies_all_themes_and_system_polarity() => wpf.Run(() =>
    {
        int events = 0;
        void Count(object? sender, EventArgs e) => events++;
        ThemeManager.Changed += Count;
        try
        {
            ThemeManager.SystemIsDark = () => false;
            var lightSystem = ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.System, albumTint: false, MotionMode.Full);
            Assert.False(lightSystem.IsDark);
            Assert.Equal("#F3F6FA", lightSystem.Bg.ToHex());
            Assert.Equal(Color.FromRgb(0xF3, 0xF6, 0xFA), ((SolidColorBrush)Application.Current.Resources["AeBgBrush"]).Color);
            Assert.Equal(1, events);

            // Reapplying identical inputs must be a no-op (no duplicate resource rebuild or Changed event).
            ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.System, albumTint: false, MotionMode.Full);
            Assert.Equal(1, events);

            ThemeManager.SystemIsDark = () => true;
            var darkSystem = ThemeManager.Reapply();
            Assert.True(darkSystem.IsDark);
            Assert.Equal("#101319", darkSystem.Bg.ToHex());
            Assert.Equal(2, events);

            var pressingLight = ThemeManager.Apply(VisualTheme.Pressing, AppearanceMode.Light, albumTint: false, MotionMode.Full);
            Assert.False(pressingLight.IsDark);
            Assert.Equal("#F6F1E7", pressingLight.Bg.ToHex());
            Assert.Equal(new CornerRadius(6), (CornerRadius)Application.Current.Resources["AeCardRadius"]);
            Assert.Contains("Georgia", ((FontFamily)Application.Current.Resources["AeDisplayFont"]).Source);

            var warmDark = ThemeManager.Apply(VisualTheme.WarmSilver, AppearanceMode.Dark, albumTint: false, MotionMode.Full);
            Assert.True(warmDark.IsDark);
            Assert.Equal("#141717", warmDark.Bg.ToHex());
            Assert.Equal(new CornerRadius(10), (CornerRadius)Application.Current.Resources["AeCardRadius"]);
        }
        finally { ThemeManager.Changed -= Count; }
        return Task.CompletedTask;
    });

    [Fact]
    public Task MainWindow_settings_switch_theme_appearance_album_tint_and_motion_live() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-theme-ui-");
        try
        {
            var state = new AppState
            {
                HasTrack = true,
                IsPlaying = true,
                TrackTitle = "Paper Lanterns",
                Artist = "The Night Trams",
                Genre = Genre.Rock,
                CoverSeed = new AlbumColorSeed(38, 0.14, IsNeutral: false),
                Appearance = AppearanceMode.Dark,
                Theme = VisualTheme.Graphite,
            };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            var window = new MainWindow(state, controller) { Width = 800, Height = 800, AllowClose = true, ShowInTaskbar = false };
            try
            {
                window.Show();
                await TestDialog.Idle();

                Assert.True(window.TitleLogo.IsVisible);
                Assert.Same(Brushes.Transparent, window.AmbientTintLayer.Background);
                Assert.Equal(window.Foreground.ToString(), window.SongButton.Foreground.ToString());

                // Open Settings -> App & help and verify the new Appearance controls fit cleanly.
                TestDialog.Invoke(window.SettingsButton);
                await TestDialog.Idle();
                window.SettingsNav.SelectedIndex = 2;
                await TestDialog.Idle();
                Assert.True(window.AppearanceCombo.IsVisible);
                Assert.True(window.ThemeCombo.IsVisible);
                Assert.True(window.AlbumTintToggle.IsVisible);
                Assert.True(window.MotionCombo.IsVisible);
                Assert.Equal(0, window.SettingsScroll.ScrollableWidth);

                // Search finds each new Appearance setting cleanly.
                window.SettingsSearch.Text = "warm silver";
                await TestDialog.Idle();
                Assert.True(window.ThemeCombo.IsVisible);
                window.SettingsSearch.Text = "album tint";
                await TestDialog.Idle();
                Assert.True(window.AlbumTintToggle.IsVisible);
                window.SettingsSearch.Text = "motion";
                await TestDialog.Idle();
                Assert.True(window.MotionCombo.IsVisible);

                // Switch back to App & help and change every Appearance control.
                window.SettingsNav.SelectedIndex = 2;
                await TestDialog.Idle();
                SelectComboByTag(window.AppearanceCombo, "Light");
                SelectComboByTag(window.ThemeCombo, "WarmSilver");
                window.AlbumTintToggle.IsChecked = true;
                SelectComboByTag(window.MotionCombo, "Reduced");
                await TestDialog.Idle();

                Assert.Equal(AppearanceMode.Light, state.Appearance);
                Assert.Equal(VisualTheme.WarmSilver, state.Theme);
                Assert.True(state.AlbumTint);
                Assert.Equal(MotionMode.Reduced, state.Motion);
                Assert.False(ThemeManager.Current.IsDark);
                Assert.Equal(window.Foreground.ToString(), window.SongButton.Foreground.ToString());

                var ambient = Assert.IsType<RadialGradientBrush>(window.AmbientTintLayer.Background);
                Assert.True(ambient.IsFrozen);

                // Stopping playback removes the ambient tint cleanly without leaving stale cover color.
                state.HasTrack = false;
                await TestDialog.Idle();
                Assert.Same(Brushes.Transparent, window.AmbientTintLayer.Background);

                // Resuming playback restores the frozen tint, and turning Album tint off clears it.
                state.HasTrack = true;
                await TestDialog.Idle();
                Assert.IsType<RadialGradientBrush>(window.AmbientTintLayer.Background);
                window.AlbumTintToggle.IsChecked = false;
                await TestDialog.Idle();
                Assert.Same(Brushes.Transparent, window.AmbientTintLayer.Background);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public Task EqVisualizer_stops_rendering_under_reduced_or_off_motion_and_when_hidden() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-theme-motion-");
        try
        {
            ThemeManager.SystemAnimationsEnabled = () => true;
            var state = new AppState
            {
                HasTrack = true,
                IsPlaying = true,
                Genre = Genre.Electronic,
                Appearance = AppearanceMode.Dark,
                Motion = MotionMode.Full,
            };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            var window = new MainWindow(state, controller) { Width = 800, Height = 800, AllowClose = true, ShowInTaskbar = false };
            try
            {
                window.Show();
                await TestDialog.Idle();
                Assert.True(window.MainEq.IsAnimatingForTesting);

                state.Motion = MotionMode.Off;
                await TestDialog.Idle();
                Assert.False(window.MainEq.IsAnimatingForTesting);

                state.Motion = MotionMode.Reduced;
                await TestDialog.Idle();
                Assert.False(window.MainEq.IsAnimatingForTesting);

                state.Motion = MotionMode.Full;
                await TestDialog.Idle();
                Assert.True(window.MainEq.IsAnimatingForTesting);

                // Opening Settings hides MainEq and must detach CompositionTarget.Rendering.
                TestDialog.Invoke(window.SettingsButton);
                await TestDialog.Idle();
                Assert.False(window.MainEq.IsAnimatingForTesting);

                TestDialog.Invoke(window.SettingsButton);
                await TestDialog.Idle();
                Assert.True(window.MainEq.IsAnimatingForTesting);

                // Windows "Show animations" off bounds MotionMode.Full to Reduced (no idle visualizer loop).
                ThemeManager.SystemAnimationsEnabled = () => false;
                ThemeManager.Reapply();
                await TestDialog.Idle();
                Assert.False(window.MainEq.IsAnimatingForTesting);
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public Task CoverImage_decode_with_seed_extracts_chromatic_seed_and_handles_grayscale() => wpf.Run(() =>
    {
        var crimsonPng = MakePng(32, 32, Color.FromRgb(215, 35, 40));
        var (cover, seed) = CoverImage.DecodeWithSeed(crimsonPng);
        Assert.NotNull(cover);
        Assert.NotNull(seed);
        Assert.False(seed.Value.IsNeutral);
        Assert.InRange(seed.Value.Hue, 10, 45);

        var grayPng = MakePng(32, 32, Color.FromRgb(128, 128, 128));
        var (grayCover, graySeed) = CoverImage.DecodeWithSeed(grayPng);
        Assert.NotNull(grayCover);
        Assert.NotNull(graySeed);
        Assert.True(graySeed.Value.IsNeutral);
        return Task.CompletedTask;
    });

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        throw new InvalidOperationException($"No ComboBoxItem with Tag '{tag}'.");
    }

    private static byte[] MakePng(int width, int height, Color color)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = color.B;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.R;
            pixels[i + 3] = 255;
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}

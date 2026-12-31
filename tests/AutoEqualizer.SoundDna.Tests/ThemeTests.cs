using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Headphones;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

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

    [Fact]
    public Task Primary_buttons_meet_wcag_aa_contrast_across_all_light_and_dark_themes() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-theme-contrast-");
        try
        {
            var state = new AppState
            {
                HasTrack = true,
                TrackTitle = "Paper Lanterns",
                Artist = "The Night Trams",
                Genre = Genre.Rock,
                CoverSeed = new AlbumColorSeed(38, 0.14, IsNeutral: false),
                Appearance = AppearanceMode.Dark,
                Theme = VisualTheme.Graphite,
            };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName)
            {
                WatchingOutputForTesting = true,
            };
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Test headphones", OutputStatus.Registered));
            state.ApoState = ApoState.Ready;
            var window = new MainWindow(state, controller) { Width = 800, Height = 800, AllowClose = true, ShowInTaskbar = false };
            try
            {
                window.Show();
                state.ApoState = ApoState.Ready;
                await TestDialog.Idle();
                Assert.True(window.CalibrateButton.IsEnabled);

                var cases = new (VisualTheme Theme, AppearanceMode Appearance, bool AlbumTint)[]
                {
                    (VisualTheme.Graphite, AppearanceMode.Light, false),
                    (VisualTheme.WarmSilver, AppearanceMode.Light, false),
                    (VisualTheme.Pressing, AppearanceMode.Light, false),
                    (VisualTheme.Graphite, AppearanceMode.Light, true),
                    (VisualTheme.Graphite, AppearanceMode.Dark, false),
                    (VisualTheme.WarmSilver, AppearanceMode.Dark, false),
                    (VisualTheme.Pressing, AppearanceMode.Dark, false),
                };

                foreach (var (theme, appearance, albumTint) in cases)
                {
                    state.Theme = theme;
                    state.Appearance = appearance;
                    state.AlbumTint = albumTint;
                    await TestDialog.Idle();

                    var bgBase = ResolveColor("AeBgBrush");
                    AssertBrushPairContrast(ResolveBrush("AccentButtonForeground"), ResolveBrush("AccentButtonBackground"), bgBase, $"{theme}/{appearance}/AlbumTint={albumTint} AccentButton");
                    AssertBrushPairContrast(ResolveBrush("AccentButtonForegroundPointerOver"), ResolveBrush("AccentButtonBackgroundPointerOver"), bgBase, $"{theme}/{appearance}/AlbumTint={albumTint} AccentButtonHover");
                    AssertBrushPairContrast(ResolveBrush("AccentButtonForegroundPressed"), ResolveBrush("AccentButtonBackgroundPressed"), bgBase, $"{theme}/{appearance}/AlbumTint={albumTint} AccentButtonPressed");
                    AssertBrushPairContrast(ResolveBrush("TextOnAccentFillColorPrimaryBrush"), ResolveBrush("AccentFillColorDefaultBrush"), bgBase, $"{theme}/{appearance}/AlbumTint={albumTint} AccentFillDefault");

                    foreach (var button in new Wpf.Ui.Controls.Button[] { window.CalibrateButton, window.EditorSaveButton, window.ApoActionButton, window.HeadphonesHear })
                    {
                        AssertBrushPairContrast(button.Foreground, button.Background, bgBase, $"{theme}/{appearance} {button.Name}");
                    }
                }
            }
            finally { window.Close(); }
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public Task Secondary_windows_preserve_contrast_in_light_mode() => wpf.Run(async () =>
    {
        ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Light, albumTint: false, MotionMode.Reduced);
        var lightBg = Color.FromRgb(0xF3, 0xF6, 0xFA);

        // My Sound window (Intro + Round 1 with ComparisonView) must adopt the Light palette instead of keeping dark-mode hint text.
        await TestDialog.Show(async dialog =>
        {
            var winBg = Assert.IsType<SolidColorBrush>(((Grid)dialog.Window.Content).Background).Color;
            Assert.Equal(lightBg, winBg);
            AssertVisibleTextContrast(dialog.Window, winBg, "SoundDna Intro (Light)");
            AssertBrushPairContrast(dialog.Window.StartButton.Foreground, dialog.Window.StartButton.Background, winBg, "SoundDna StartButton (Light)");

            TestDialog.Invoke(dialog.Window.StartButton);
            await TestDialog.Idle();
            AssertVisibleTextContrast(dialog.Window, winBg, "SoundDna Round 1 (Light)");
        });

        // Overlay window hosts EqVisualizer and must adopt Light surface and ink too.
        var state = new AppState { HasTrack = true, TrackTitle = "Paper Lanterns", Genre = Genre.Rock, OverlayOpacity = 1 };
        var overlay = new OverlayWindow(state) { ShowInTaskbar = false };
        try
        {
            overlay.Show();
            await TestDialog.Idle();
            var surface = ResolveColor("AeSurfaceBrush");
            AssertVisibleTextContrast(overlay, surface, "OverlayWindow (Light)");
        }
        finally { overlay.Close(); }
    });

    [Fact]
    public Task Headphones_window_updates_dynamic_colors_on_live_theme_switch() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-theme-headphones-");
        try
        {
            var state = new AppState
            {
                OnlineLookup = false,
                ApoState = ApoState.Ready,
                Appearance = AppearanceMode.Light,
                Theme = VisualTheme.Graphite,
            };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName)
            {
                WatchingOutputForTesting = true,
                IgnoresRealCallsForTesting = true,
            };
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Headphones (JBL TUNE520BT)", OutputStatus.Registered));

            ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Light, albumTint: false, MotionMode.Reduced);
            var jblMatch = HeadphoneCatalog.Default.Search("JBL", 1)[0];
            var headphones = new HeadphonesWindow(state, controller, jblMatch) { ShowInTaskbar = false };
            try
            {
                headphones.Show();
                await TestDialog.Idle();

                Color ShellBg() => Assert.IsType<SolidColorBrush>(Assert.IsType<Border>(((Grid)headphones.Content).Children[0]).Background).Color;

                // 1. Model details (including programmatically built Facts) update live on Light -> Dark while preserving selection.
                Assert.Equal(Visibility.Visible, headphones.Panel.Visibility);
                Assert.True(headphones.Facts.Children.Count > 0);
                var selectedModel = headphones.ModelName.Text;
                Assert.Equal(ResolveColor("AeBgBrush"), ShellBg());
                AssertVisibleTextContrast(headphones, ShellBg(), "Headphones details (Light)");

                ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Dark, albumTint: false, MotionMode.Reduced);
                await TestDialog.Idle();
                Assert.Equal(Visibility.Visible, headphones.Panel.Visibility);
                Assert.Equal(selectedModel, headphones.ModelName.Text);
                Assert.Equal(ResolveColor("AeBgBrush"), ShellBg());
                AssertVisibleTextContrast(headphones.Facts, ShellBg(), "Headphones Facts (Light -> Dark)");
                AssertVisibleTextContrast(headphones, ShellBg(), "Headphones details (Light -> Dark)");

                // 2. Search results (including measurement source descriptions and match badge) update live on Light -> Dark -> Light
                // while preserving search text, result count, and scroll position.
                ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Light, albumTint: false, MotionMode.Reduced);
                await TestDialog.Idle();

                TestDialog.Invoke(headphones.ChangeButton);
                await TestDialog.Idle();
                headphones.Words.Text = "JBL";
                await TestDialog.Idle();

                int resultCount = headphones.Results.Children.Count;
                Assert.True(resultCount > 5);
                headphones.UpdateLayout();
                headphones.ResultsScroll.ScrollToVerticalOffset(40);
                await TestDialog.Idle();
                double scrollOffset = headphones.ResultsScroll.VerticalOffset;
                Assert.True(scrollOffset > 0);

                var firstSource = Assert.IsType<TextBlock>(Assert.IsType<StackPanel>(Assert.IsType<DockPanel>(Assert.IsType<Button>(headphones.Results.Children[0]).Content).Children[^1]).Children[1]);

                var lightBg = ShellBg();
                var lightMuted = ResolveColor("AeMutedBrush");
                Assert.Equal(ResolveColor("AeBgBrush"), lightBg);
                Assert.Equal(lightMuted, Assert.IsType<SolidColorBrush>(firstSource.Foreground).Color);
                AssertVisibleTextContrast(headphones.Results, lightBg, "Headphones JBL results (Light)");
                AssertVisibleTextContrast(headphones, lightBg, "Headphones search (Light)");

                // Live switch Light -> Dark while search results stay open.
                ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Dark, albumTint: false, MotionMode.Reduced);
                await TestDialog.Idle();

                Assert.Equal("JBL", headphones.Words.Text);
                Assert.Equal(resultCount, headphones.Results.Children.Count);
                Assert.Equal(scrollOffset, headphones.ResultsScroll.VerticalOffset, 1);
                var darkBg = ShellBg();
                var darkMuted = ResolveColor("AeMutedBrush");
                Assert.Equal(ResolveColor("AeBgBrush"), darkBg);
                Assert.NotEqual(lightBg, darkBg);
                Assert.NotEqual(lightMuted, darkMuted);
                Assert.Equal(darkMuted, Assert.IsType<SolidColorBrush>(firstSource.Foreground).Color);
                AssertVisibleTextContrast(headphones.Results, darkBg, "Headphones JBL results (Light -> Dark)");
                AssertVisibleTextContrast(headphones, darkBg, "Headphones search (Light -> Dark)");

                // Live switch Dark -> Light while search results stay open.
                ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Light, albumTint: false, MotionMode.Reduced);
                await TestDialog.Idle();

                Assert.Equal("JBL", headphones.Words.Text);
                Assert.Equal(resultCount, headphones.Results.Children.Count);
                Assert.Equal(scrollOffset, headphones.ResultsScroll.VerticalOffset, 1);
                Assert.Equal(lightBg, ShellBg());
                Assert.Equal(lightMuted, Assert.IsType<SolidColorBrush>(firstSource.Foreground).Color);
                AssertVisibleTextContrast(headphones.Results, lightBg, "Headphones JBL results (Dark -> Light)");
                AssertVisibleTextContrast(headphones, lightBg, "Headphones search (Dark -> Light)");
            }
            finally { headphones.Close(); }
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public Task EqVisualizer_settles_to_target_when_minimized_mid_transition() => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-theme-minimize-");
        var previousAnimates = Why.WhyPanel.Animates;
        try
        {
            ThemeManager.SystemAnimationsEnabled = () => true;
            Why.WhyPanel.Animates = () => true;

            var state = new AppState
            {
                HasTrack = true,
                IsPlaying = false,
                Genre = Genre.Flat,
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

                double[] zeros = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
                double[] sixes = [6, 6, 6, 6, 6, 6, 6, 6, 6, 6];

                // 1. Normal Gains transition minimized mid-flight must detach and settle to +6 dB (not stay frozen halfway).
                window.MainEq.Gains = sixes;
                Assert.True(window.MainEq.IsAnimatingForTesting);
                await Task.Delay(50);

                window.WindowState = WindowState.Minimized;
                await TestDialog.Idle();
                Assert.False(window.MainEq.IsAnimatingForTesting);
                Assert.All(window.MainEq.DisplayGainsForTesting, g => Assert.InRange(g, 5.99, 6.01));

                window.WindowState = WindowState.Normal;
                await TestDialog.Idle();
                Assert.All(window.MainEq.DisplayGainsForTesting, g => Assert.InRange(g, 5.99, 6.01));

                // 2. Explain transition minimized mid-flight must also settle to +6 dB and remain settled after restore.
                window.MainEq.Explain(new EqVisualizer.Change(zeros, sixes, ShowChange: false, Range: 12), TimeSpan.FromMilliseconds(500), grow: true);
                Assert.True(window.MainEq.IsAnimatingForTesting);
                await Task.Delay(50);

                window.WindowState = WindowState.Minimized;
                await TestDialog.Idle();
                Assert.False(window.MainEq.IsAnimatingForTesting);
                Assert.All(window.MainEq.DisplayGainsForTesting, g => Assert.InRange(g, 5.99, 6.01));

                window.WindowState = WindowState.Normal;
                await TestDialog.Idle();
                Assert.False(window.MainEq.IsAnimatingForTesting);
                Assert.All(window.MainEq.DisplayGainsForTesting, g => Assert.InRange(g, 5.99, 6.01));

                // 3. Starting Explain while already minimized must never attach a rendering loop and must settle immediately.
                window.WindowState = WindowState.Minimized;
                await TestDialog.Idle();
                double[] threes = [3, 3, 3, 3, 3, 3, 3, 3, 3, 3];
                window.MainEq.Explain(new EqVisualizer.Change(zeros, threes, ShowChange: false, Range: 12), TimeSpan.FromMilliseconds(500), grow: true);
                Assert.False(window.MainEq.IsAnimatingForTesting);
                Assert.All(window.MainEq.DisplayGainsForTesting, g => Assert.InRange(g, 2.99, 3.01));
            }
            finally { window.Close(); }
        }
        finally
        {
            Why.WhyPanel.Animates = previousAnimates;
            folder.Delete(true);
        }
    });

    [Fact]
    public Task ThemeManager_ResetForTesting_does_not_accumulate_merged_dictionaries() => wpf.Run(() =>
    {
        int baseline = Application.Current.Resources.MergedDictionaries.Count;
        for (int i = 0; i < 10; i++)
        {
            ThemeManager.ResetForTesting();
            var theme = (VisualTheme)(i % 3);
            var appearance = i % 2 == 0 ? AppearanceMode.Light : AppearanceMode.Dark;
            ThemeManager.Apply(theme, appearance, albumTint: false, MotionMode.Full);
        }

        Assert.Equal(baseline, Application.Current.Resources.MergedDictionaries.Count);
        return Task.CompletedTask;
    });

    private static Brush ResolveBrush(string key) => Assert.IsAssignableFrom<Brush>(Application.Current.TryFindResource(key));

    private static Color ResolveColor(string key) => Assert.IsType<SolidColorBrush>(Application.Current.TryFindResource(key)).Color;

    private static void AssertVisibleTextContrast(DependencyObject root, Color windowBg, string context)
    {
        int checkedBlocks = 0;
        foreach (var tb in Descendants<TextBlock>(root))
        {
            if (!tb.IsVisible || !tb.IsEnabled || string.IsNullOrWhiteSpace(tb.Text)) continue;
            if (EffectiveOpacity(tb) < 0.9) continue;
            if (tb.Foreground is not SolidColorBrush fgBrush) continue;
            var bg = EffectiveBackground(tb, windowBg);
            var fg = Composite(fgBrush.Color, bg);
            double ratio = Contrast(fg, bg);
            Assert.True(ratio >= 4.5, $"{context}: TextBlock '{tb.Name}' (\"{tb.Text}\") contrast {ratio:F2}:1 (< 4.5:1) fg={fg} bg={bg}");
            checkedBlocks++;
        }
        Assert.True(checkedBlocks > 0, $"{context}: expected at least one visible TextBlock.");
    }

    private static void AssertBrushPairContrast(Brush fgBrush, Brush bgBrush, Color backdrop, string context)
    {
        var bgColor = bgBrush is SolidColorBrush bgSolid ? Composite(bgSolid.Color, backdrop) : backdrop;
        var fgColor = fgBrush is SolidColorBrush fgSolid ? Composite(fgSolid.Color, bgColor) : throw new Xunit.Sdk.XunitException($"{context}: foreground is not a SolidColorBrush.");
        double ratio = Contrast(fgColor, bgColor);
        Assert.True(ratio >= 4.5, $"{context}: contrast {ratio:F2}:1 (< 4.5:1) fg={fgColor} bg={bgColor}");
    }

    private static double EffectiveOpacity(DependencyObject node)
    {
        double opacity = 1.0;
        for (DependencyObject? cur = node; cur is not null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is UIElement el)
            {
                if (!el.IsEnabled) return 0;
                opacity *= el.Opacity;
            }
        }
        return opacity;
    }

    private static Color EffectiveBackground(DependencyObject node, Color fallback)
    {
        var layers = new Stack<Color>();
        for (DependencyObject? cur = VisualTreeHelper.GetParent(node); cur is not null; cur = VisualTreeHelper.GetParent(cur))
        {
            Brush? brush = cur switch
            {
                Wpf.Ui.Controls.ToggleSwitch => null,
                Border b => b.Background,
                Panel p => p.Background,
                Control c => c.Background,
                _ => null,
            };
            if (brush is SolidColorBrush solid && solid.Color.A > 0)
                layers.Push(solid.Color);
        }

        Color current = fallback;
        while (layers.Count > 0)
            current = Composite(layers.Pop(), current);
        return current;
    }

    private static Color Composite(Color top, Color bottom)
    {
        if (top.A == 255) return top;
        double a = top.A / 255.0;
        return Color.FromRgb(
            (byte)Math.Round(top.R * a + bottom.R * (1 - a)),
            (byte)Math.Round(top.G * a + bottom.G * (1 - a)),
            (byte)Math.Round(top.B * a + bottom.B * (1 - a)));
    }

    private static double Contrast(Color a, Color b) =>
        ColorContrast.Ratio(new RgbColor(a.R, a.G, a.B), new RgbColor(b.R, b.G, b.B));

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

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

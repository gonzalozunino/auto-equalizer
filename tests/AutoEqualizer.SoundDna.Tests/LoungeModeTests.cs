using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>
/// Regression tests for Listening Room V4.1 PR 3/3 Lounge Mode:
/// Studio/Lounge/Overlay/Settings transitions, Escape return, settings persistence,
/// editorial typography, real read-only SMTC progress display (no transport controls),
/// auto-hiding idle chrome waking on pointer/keyboard focus, timer suspension when minimized,
/// idempotent EQ | Original selector, call override priority, output summary truncation,
/// responsive layouts, and WCAG AA contrast across all 3 themes in Light and Dark.
/// </summary>
[Collection(WpfCollection.Name)]
public class LoungeModeTests(WpfThread wpf)
{
    private static readonly OutputDevice LongHeadphones = new(
        Guid.NewGuid(),
        "Sony WH-1000XM5 Wireless Noise Cancelling Headphones Stereo Hands-Free Audio",
        OutputStatus.Registered);

    private static readonly OutputDevice Speakers = new(
        Guid.NewGuid(),
        "Speakers (Realtek(R) Audio)",
        OutputStatus.Registered);

    private static readonly HeadphoneCorrection TestCorrection = new(
        "Sony WH-1000XM5",
        "AutoEq (Oratory1990)",
        [new PeqFilter(FilterType.Peak, 1000, -2.5, 1.4)]);

    private Task Run(
        Func<AppState, AutoEqController, MainWindow, string, Task> steps,
        double width = 800,
        double height = 700,
        OutputDevice? output = null) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-lounge-");
        try
        {
            ThemeManager.ResetForTesting();
            ThemeManager.SystemIsDark = () => true;
            ThemeManager.SystemAnimationsEnabled = () => false;

            var state = new AppState
            {
                OnlineLookup = false,
                ApoState = ApoState.Ready,
                HasTrack = true,
                TrackTitle = "Giorgio by Moroder",
                Artist = "Daft Punk",
                Album = "Random Access Memories",
                IsPlaying = true,
                Motion = MotionMode.Off,
            };

            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName)
            {
                WatchingOutputForTesting = true,
                IgnoresRealCallsForTesting = true,
            };
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            controller.SelectOutputForTesting(output ?? Speakers);

            var window = new MainWindow(state, controller)
            {
                AllowClose = true,
                ShowInTaskbar = false,
                Width = width,
                Height = height,
            };
            try
            {
                window.Show();
                state.ApoState = ApoState.Ready;
                await WaitForApplied(controller);
                await steps(state, controller, window, folder.FullName);
            }
            finally
            {
                window.Close();
                ThemeManager.ResetForTesting();
            }
        }
        finally
        {
            folder.Delete(true);
        }
    });

    [Fact]
    public Task Entering_and_exiting_lounge_swaps_views_handles_escape_settings_editor_and_persistence() => Run(async (state, _, window, folder) =>
    {
        // Starts in Studio by default.
        Assert.False(state.LoungeMode);
        Assert.True(window.Body.IsVisible);
        Assert.True(window.StudioToolbar.IsVisible);
        Assert.False(window.LoungePanel.IsVisible);

        // Entering Lounge from Studio toolbar swaps to LoungePanel and hides Studio chrome.
        TestDialog.Invoke(window.LoungeButton);
        await TestDialog.Idle();
        Assert.True(state.LoungeMode);
        Assert.True(window.LoungePanel.IsVisible);
        Assert.False(window.Body.IsVisible);
        Assert.False(window.StudioToolbar.IsVisible);

        // Opening Settings from Lounge and clicking Done returns cleanly to Lounge Mode.
        window.ShowSettings(refreshOutput: true);
        await TestDialog.Idle();
        Assert.True(window.SettingsPanel.IsVisible);
        Assert.False(window.LoungePanel.IsVisible);

        var doneButton = TestDialog.Descendants(window.SettingsPanel)
            .OfType<Button>()
            .First(b => Equals(b.Content, "Done"));
        TestDialog.Invoke(doneButton);
        await TestDialog.Idle();
        Assert.False(window.SettingsPanel.IsVisible);
        Assert.True(state.LoungeMode);
        Assert.True(window.LoungePanel.IsVisible);
        Assert.False(window.Body.IsVisible);

        // Pressing Escape exits Lounge back to Studio.
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
        {
            RoutedEvent = UIElement.PreviewKeyDownEvent,
        });
        await TestDialog.Idle();
        Assert.False(state.LoungeMode);
        Assert.False(window.LoungePanel.IsVisible);
        Assert.True(window.Body.IsVisible);
        Assert.True(window.StudioToolbar.IsVisible);

        // Entering Lounge while the preset editor is open closes the editor cleanly.
        var editJazz = TestDialog.Descendants(window.PresetGrid).OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == "Edit Jazz");
        TestDialog.Invoke(editJazz);
        await TestDialog.Idle();
        Assert.True(window.EditorPanel.IsVisible);
        Assert.NotNull(state.PreviewGains);

        state.LoungeMode = true;
        await TestDialog.Idle();
        Assert.True(window.LoungePanel.IsVisible);
        Assert.Null(state.PreviewGains);

        // Returning to Studio via the Lounge Studio button restores Studio browse view.
        TestDialog.Invoke(window.LoungePanel.LoungeStudioButton);
        await TestDialog.Idle();
        Assert.False(state.LoungeMode);
        Assert.True(window.Body.IsVisible);
        Assert.True(window.BrowsePanel.IsVisible);

        // Clicking Overlay from Lounge requests Overlay mode cleanly.
        state.LoungeMode = true;
        await TestDialog.Idle();
        TestDialog.Invoke(window.LoungePanel.LoungeOverlayButton);
        await TestDialog.Idle();
        Assert.True(state.OverlayVisible);
        state.OverlayVisible = false;

        // Settings persistence round-trips LoungeMode cleanly.
        var settingsPath = Path.Combine(folder, "settings.json");
        new Settings { LoungeMode = true }.Save(settingsPath);
        Assert.True(Settings.Load(settingsPath).LoungeMode);
    });

    [Fact]
    public Task Lounge_displays_editorial_metadata_real_timeline_and_omits_transport_controls() => Run(async (state, controller, window, _) =>
    {
        controller.PickGenre(Genre.Electronic);
        state.AutoMode = true;
        await WaitForApplied(controller);

        state.LoungeMode = true;
        await TestDialog.Idle();

        var lounge = window.LoungePanel;
        Assert.Equal("ELECTRONIC  ·  AUTO BY GENRE", lounge.KickerText.Text);
        Assert.Equal("Giorgio by Moroder", lounge.LoungeTitle.Text);
        Assert.Contains("Georgia", lounge.LoungeTitle.FontFamily.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Daft Punk  ·  Random Access Memories", lounge.LoungeArtist.Text);

        // Progress bar stays hidden when no real SMTC timeline is reported (never fakes progress).
        controller.TimelineForTesting = () => null;
        lounge.RefreshTimeline();
        Assert.Equal(Visibility.Collapsed, lounge.ProgressPanel.Visibility);

        // When real timeline is reported, elapsed/duration/fill update accurately.
        controller.TimelineForTesting = () => (TimeSpan.FromSeconds(222), TimeSpan.FromSeconds(544));
        lounge.RefreshTimeline();
        Assert.Equal(Visibility.Visible, lounge.ProgressPanel.Visibility);
        Assert.Equal("3:42", lounge.ElapsedText.Text);
        lounge.UpdateLayout();
        double Left(FrameworkElement element) => element.TransformToAncestor(lounge).Transform(new Point()).X;
        Assert.Equal(Left(lounge.LoungeTitle), Left(lounge.ElapsedText), 0);
        // And it ends where the EQ does.
        Assert.Equal(Left(lounge.LoungeEq) + lounge.LoungeEq.ActualWidth, Left(lounge.DurationText) + lounge.DurationText.ActualWidth, 0);
        Assert.Equal("9:04", lounge.DurationText.Text);
        Assert.Equal(222.0 / 544.0, lounge.ProgressFill.ScaleX, 3);

        // Lounge must never introduce playback transport controls (Play/Pause/Next/Previous).
        var buttonNames = TestDialog.Descendants(lounge).OfType<Button>()
            .Select(b => $"{AutomationProperties.GetName(b)} {b.Content}")
            .ToArray();
        Assert.DoesNotContain(buttonNames, n => n.Contains("Play", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(buttonNames, n => n.Contains("Pause", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(buttonNames, n => n.Contains("Next", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(buttonNames, n => n.Contains("Previous", StringComparison.OrdinalIgnoreCase));

        // Clearing playback switches to calm idle copy and stops timeline polling.
        controller.OnMediaChangedForTesting(null, false, "");
        await TestDialog.Idle();
        Assert.Equal("Nothing playing", lounge.LoungeTitle.Text);
        Assert.Equal(Visibility.Collapsed, lounge.ProgressPanel.Visibility);
        Assert.False(lounge.IsProgressTimerRunning);
    });

    [Fact]
    public Task Lounge_chrome_auto_hides_on_idle_wakes_on_activity_and_stops_timers_when_minimized() => Run(async (state, controller, window, _) =>
    {
        controller.TimelineForTesting = () => (TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(200));
        state.LoungeMode = true;
        await TestDialog.Idle();

        var lounge = window.LoungePanel;
        Assert.False(lounge.IsChromeIdle);
        Assert.Equal(1.0, lounge.TopChrome.Opacity, 2);
        Assert.Equal(1.0, lounge.ActionChrome.Opacity, 2);
        Assert.True(lounge.IsIdleTimerRunning);
        Assert.True(lounge.IsProgressTimerRunning);

        // Entering idle hides chrome visually while preserving Visibility.Visible so Tab focus can still wake it.
        lounge.EnterIdleForTesting();
        await TestDialog.Idle();
        Assert.True(lounge.IsChromeIdle);
        Assert.Equal(0.0, lounge.TopChrome.Opacity, 2);
        Assert.Equal(0.0, lounge.ActionChrome.Opacity, 2);
        Assert.False(lounge.TopChrome.IsHitTestVisible);
        Assert.False(lounge.ActionChrome.IsHitTestVisible);
        Assert.Equal(Visibility.Visible, lounge.TopChrome.Visibility);
        Assert.Equal(Visibility.Visible, lounge.ActionChrome.Visibility);

        // Windows can report the pointer for the first time after the buttons left. That only says where it is.
        var fresh = new IdleChrome(() => true, lounge.LoungeEq);
        Assert.False(fresh.PointerMoved(new Point(5, 5)));
        Assert.False(fresh.PointerMoved(new Point(5, 5)));
        Assert.True(fresh.PointerMoved(new Point(9, 5)));

        // A move that Windows reports for a pointer that stays where it was doesn't wake it, not even the first. A real one does.
        lounge.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.PreviewMouseMoveEvent });
        Assert.True(lounge.IsChromeIdle);
        lounge.Chrome.PointerMoved(new Point(-500, -500));
        lounge.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.PreviewMouseMoveEvent });
        await TestDialog.Idle();
        Assert.False(lounge.IsChromeIdle);
        Assert.Equal(1.0, lounge.TopChrome.Opacity, 2);
        Assert.Equal(1.0, lounge.ActionChrome.Opacity, 2);
        Assert.True(lounge.TopChrome.IsHitTestVisible);

        // Keyboard activity also wakes idle chrome.
        lounge.EnterIdleForTesting();
        Assert.True(lounge.IsChromeIdle);
        lounge.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Tab)
        {
            RoutedEvent = UIElement.PreviewKeyDownEvent,
        });
        await TestDialog.Idle();
        Assert.False(lounge.IsChromeIdle);
        Assert.Equal(1.0, lounge.TopChrome.Opacity, 2);

        // Active call keeps chrome awake so Resume EQ stays visible and discoverable.
        state.PauseForCalls = true;
        var call = new AudioContext(AudioContextKind.Call, "Call", "Zoom is using your microphone");
        controller.UpdateCallContext(call, TimeSpan.Zero);
        controller.UpdateCallContext(call, TimeSpan.FromSeconds(5));
        await TestDialog.Idle();
        lounge.EnterIdleForTesting();
        Assert.False(lounge.IsChromeIdle);
        Assert.Equal(1.0, lounge.TopChrome.Opacity, 2);
        Assert.Equal(Visibility.Visible, lounge.LoungeContextChip.Visibility);
        Assert.Equal(Visibility.Visible, lounge.LoungeResumeEqButton.Visibility);
        controller.OverrideCall();
        await TestDialog.Idle();

        // Minimizing stops all Lounge background timers and curve animation immediately.
        window.WindowState = WindowState.Minimized;
        await TestDialog.Idle();
        Assert.False(lounge.IsIdleTimerRunning);
        Assert.False(lounge.IsProgressTimerRunning);
        Assert.False(lounge.LoungeEq.IsAnimatingForTesting);

        // Restoring resumes timers cleanly; exiting Lounge stops them again.
        window.WindowState = WindowState.Normal;
        await TestDialog.Idle();
        Assert.True(lounge.IsProgressTimerRunning);
        Assert.True(lounge.IsIdleTimerRunning);

        state.LoungeMode = false;
        await TestDialog.Idle();
        Assert.False(lounge.IsIdleTimerRunning);
        Assert.False(lounge.IsProgressTimerRunning);
    });

    [Fact]
    public Task Lounge_idempotent_bypass_output_summary_call_override_and_live_theme_contrast() => Run(async (state, controller, window, _) =>
    {
        controller.PickGenre(Genre.Rock);
        await WaitForApplied(controller);

        state.LoungeMode = true;
        await TestDialog.Idle();
        var lounge = window.LoungePanel;

        // Idempotent EQ | Original segment actions.
        Assert.Equal("EQ", lounge.BypassActiveState);
        TestDialog.Invoke(lounge.LoungeEqButton);
        await TestDialog.Idle();
        Assert.Equal("EQ", lounge.BypassActiveState);
        Assert.False(state.Bypassed);

        TestDialog.Invoke(lounge.LoungeOriginalButton);
        await TestDialog.Idle();
        Assert.Equal("Original", lounge.BypassActiveState);
        Assert.True(state.Bypassed);
        Assert.True(lounge.LoungeEq.Opacity < 0.6);
        Assert.Equal(" · Original", lounge.LoungeOutputStatusText.Text);

        TestDialog.Invoke(lounge.LoungeOriginalButton);
        await TestDialog.Idle();
        Assert.Equal("Original", lounge.BypassActiveState);

        TestDialog.Invoke(lounge.LoungeEqButton);
        await TestDialog.Idle();
        Assert.Equal("EQ", lounge.BypassActiveState);
        Assert.Equal(1.0, lounge.LoungeEq.Opacity, 2);

        // Long Bluetooth output with headphone correction stays unclipped; speakers never show headphone correction.
        controller.SelectOutputForTesting(LongHeadphones);
        controller.SetHeadphones(new HeadphoneSetting(TestCorrection, Amount: 1.0, Enabled: true));
        await WaitForApplied(controller);
        window.UpdateLayout();

        Assert.Equal(Visibility.Visible, lounge.LoungeOutputBar.Visibility);
        Assert.Equal(LongHeadphones.Name, lounge.LoungeOutputDeviceText.Text);
        Assert.Equal(" · Headphone correction on", lounge.LoungeOutputStatusText.Text);
        var statusBounds = lounge.LoungeOutputStatusText.TransformToAncestor(lounge)
            .TransformBounds(new Rect(lounge.LoungeOutputStatusText.RenderSize));
        Assert.True(statusBounds.Right <= lounge.ActualWidth + 1,
            $"Lounge output status clipped: right={statusBounds.Right:F1} width={lounge.ActualWidth:F1}");

        controller.SelectOutputForTesting(Speakers);
        await WaitForApplied(controller);
        Assert.DoesNotContain("Headphone correction", lounge.LoungeOutputStatusText.Text, StringComparison.OrdinalIgnoreCase);

        // Call priority + explicit Resume EQ override clears Original and keeps EQ active when call ends.
        Assert.True(controller.SetBypass(true));
        await TestDialog.Idle();
        state.PauseForCalls = true;
        var call = new AudioContext(AudioContextKind.Call, "Call", "Teams is using your microphone");
        controller.UpdateCallContext(call, TimeSpan.Zero);
        controller.UpdateCallContext(call, TimeSpan.FromSeconds(5));
        await TestDialog.Idle();

        Assert.False(lounge.LoungeBypassContainer.IsEnabled);
        Assert.False(lounge.LoungeAssistantButton.IsEnabled);
        Assert.Equal(Visibility.Visible, lounge.LoungeCallOutline.Visibility);
        Assert.Equal(" · Paused for call", lounge.LoungeOutputStatusText.Text);

        TestDialog.Invoke(lounge.LoungeResumeEqButton);
        await TestDialog.Idle();
        Assert.False(state.InCall);
        Assert.Equal("EQ", lounge.BypassActiveState);
        Assert.Equal(Visibility.Collapsed, lounge.LoungeCallOutline.Visibility);

        controller.UpdateCallContext(AudioContext.None, TimeSpan.FromSeconds(20));
        controller.UpdateCallContext(AudioContext.None, TimeSpan.FromSeconds(28));
        await TestDialog.Idle();
        Assert.Equal("EQ", lounge.BypassActiveState);

        // Live contrast check (>= 4.5:1) across all 3 themes in Light and Dark + Album Glow tint.
        state.CoverSeed = new AlbumColorSeed(24.0, 0.14, false);
        var themes = new[] { VisualTheme.Graphite, VisualTheme.WarmSilver, VisualTheme.Pressing };
        var appearances = new[] { AppearanceMode.Light, AppearanceMode.Dark };

        foreach (var theme in themes)
        {
            foreach (var appearance in appearances)
            {
                state.Theme = theme;
                state.Appearance = appearance;
                state.AlbumTint = theme == VisualTheme.Graphite;
                await TestDialog.Idle();

                var bg = ResolveColor("AeBgBrush");
                AssertBrushPairContrast(lounge.LoungeTitle.Foreground, ResolveBrush("AeBgBrush"), bg, $"{theme}/{appearance} LoungeTitle");
                AssertBrushPairContrast(lounge.LoungeArtist.Foreground, ResolveBrush("AeBgBrush"), bg, $"{theme}/{appearance} LoungeArtist");
                AssertBrushPairContrast(lounge.KickerText.Foreground, ResolveBrush("AeBgBrush"), bg, $"{theme}/{appearance} KickerText");
                AssertBrushPairContrast(lounge.LoungeEqSegmentText.Foreground, lounge.LoungeEqSegment.Background, bg, $"{theme}/{appearance} LoungeEQ");
                AssertBrushPairContrast(lounge.LoungeAssistantButton.Foreground, lounge.LoungeAssistantButton.Background, bg, $"{theme}/{appearance} LoungeAssistant");
                AssertBrushPairContrast(lounge.LoungeStudioButton.Foreground, lounge.LoungeStudioButton.Background, bg, $"{theme}/{appearance} LoungeStudio");
            }
        }

        // Verify Original segment contrast in Light and Dark too.
        Assert.True(controller.SetBypass(true));
        foreach (var appearance in appearances)
        {
            state.Appearance = appearance;
            await TestDialog.Idle();
            var bg = ResolveColor("AeBgBrush");
            AssertBrushPairContrast(lounge.LoungeOriginalSegmentText.Foreground, lounge.LoungeOriginalSegment.Background, bg, $"LoungeOriginal ({appearance})");
        }
    }, width: 680, height: 640);

    [Fact]
    public Task Lounge_responsive_layouts_fit_compact_and_default_with_long_titles() => Run(async (state, controller, window, _) =>
    {
        state.TrackTitle = "Symphony No. 9 in D Minor, Op. 125 'Choral' — IV. Presto / Allegro Assai (Live Studio Remaster)";
        state.Artist = "Berliner Philharmoniker & Herbert von Karajan";
        state.Album = "Beethoven: Complete Symphonies (Deluxe Edition)";
        controller.TimelineForTesting = () => (TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(24));

        state.LoungeMode = true;
        await TestDialog.Idle();
        window.UpdateLayout();

        var lounge = window.LoungePanel;

        // Default 800x700: medium cover and clean vertical containment.
        Assert.Equal(228, lounge.CoverFrame.Width);
        Assert.Equal(34, lounge.LoungeTitle.FontSize);
        Assert.True(lounge.LoungeEq.ActualHeight >= 230, $"{lounge.LoungeEq.ActualHeight}");
        AssertLoungeFits(lounge, "default 800x700");

        // Compact 680x640: compact cover & typography, long title stays bounded, bottom EQ ribbon never clips.
        window.Width = 680;
        window.Height = 640;
        await TestDialog.Idle();
        window.UpdateLayout();

        Assert.Equal(184, lounge.CoverFrame.Width);
        Assert.Equal(27, lounge.LoungeTitle.FontSize);
        Assert.True(lounge.LoungeEq.ActualHeight >= 190, $"{lounge.LoungeEq.ActualHeight}");
        Assert.True(lounge.LoungeEq.Ribbon);
        Assert.True(lounge.LoungeTitle.ActualHeight <= lounge.LoungeTitle.MaxHeight + 1);
        AssertLoungeFits(lounge, "compact 680x640");
    });

    [Fact]
    public Task Maximized_studio_opens_catalog_and_lounge_restores_studio() => Run(async (state, _, window, _) =>
    {
        Assert.True(window.FavoriteStrip.IsVisible);
        window.WindowState = WindowState.Maximized;
        await TestDialog.Idle();
        Assert.True(window.PresetCatalog.IsVisible);
        Assert.InRange(window.PresetGrid.Columns, 1, window.PresetSplitter.IsVisible ? 2 : 5);
        Assert.Equal(window.PresetGrid.Columns, window.CustomGrid.Columns);
        if (window.PresetSplitter.IsVisible)
        {
            // Maximized, the presets never take more than a quarter, or what their heading needs.
            var most = Math.Max(340, window.Body.ActualWidth / 4) + 1;
            Assert.InRange(window.SideColumn.ActualWidth, 339, most);
            if (window.PresetSplitter.IsEnabled)
                ((System.Windows.Automation.Provider.ITransformProvider)
                    new System.Windows.Automation.Peers.GridSplitterAutomationPeer(window.PresetSplitter)).Move(-2000, 0);
            await TestDialog.Idle();
            Assert.InRange(window.SideColumn.ActualWidth, 339, most);
        }
        TestDialog.Invoke(window.LoungeButton);
        await TestDialog.Idle();
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.Equal(ResizeMode.CanMinimize, window.ResizeMode);
        Assert.False(window.AppTitleBar.ShowMaximize);
        Assert.False(window.AppTitleBar.CanMaximize);
        Assert.InRange(window.Width, 680, 800);
        Assert.InRange(window.Height, 640, 700);
        state.LoungeMode = false;
        await TestDialog.Idle();
        Assert.Equal(WindowState.Maximized, window.WindowState);
        Assert.True(window.AppTitleBar.ShowMaximize);
        Assert.True(window.PresetCatalog.IsVisible);
        window.WindowState = WindowState.Normal;
        await TestDialog.Idle();
        Assert.True(window.FavoriteStrip.IsVisible);
        Assert.Equal(940, window.Width, 0);
        Assert.Equal(720, window.Height, 0);
    }, 940, 720);

    private static async Task WaitForApplied(AutoEqController controller)
    {
        await TestDialog.Until(() => !controller.IsApplyRetryPending && !controller.IsGlideActive, "pending APO apply");
        await TestDialog.Idle();
    }

    private static void AssertLoungeFits(LoungeView lounge, string context)
    {
        lounge.UpdateLayout();
        var eqBounds = lounge.LoungeEqFrame.TransformToAncestor(lounge)
            .TransformBounds(new Rect(lounge.LoungeEqFrame.RenderSize));
        var heroBounds = lounge.HeroGrid.TransformToAncestor(lounge)
            .TransformBounds(new Rect(lounge.HeroGrid.RenderSize));
        Assert.True(heroBounds.Bottom <= eqBounds.Top + 2,
            $"{context}: HeroGrid bottom {heroBounds.Bottom:F1} overlaps LoungeEqFrame top {eqBounds.Top:F1}.");
        Assert.True(eqBounds.Top - heroBounds.Bottom <= 30,
            $"{context}: {eqBounds.Top - heroBounds.Bottom:F1} between the song and the EQ.");
        // It goes down to the edge of the window.
        Assert.InRange(lounge.ActualHeight - eqBounds.Bottom, 0, 10);
        Assert.True(eqBounds.Bottom <= lounge.ActualHeight + 1,
            $"{context}: LoungeEqFrame bottom {eqBounds.Bottom:F1} exceeds LoungeView height {lounge.ActualHeight:F1}.");
    }

    private static Brush ResolveBrush(string key) =>
        Assert.IsAssignableFrom<Brush>(Application.Current.TryFindResource(key));

    private static Color ResolveColor(string key) =>
        Assert.IsType<SolidColorBrush>(Application.Current.TryFindResource(key)).Color;

    private static void AssertBrushPairContrast(Brush fgBrush, Brush bgBrush, Color backdrop, string context)
    {
        var bg = bgBrush is SolidColorBrush bgSolid ? Composite(bgSolid.Color, backdrop) : backdrop;
        var fg = fgBrush is SolidColorBrush fgSolid
            ? Composite(fgSolid.Color, bg)
            : throw new Xunit.Sdk.XunitException($"{context}: foreground is not a SolidColorBrush.");
        double ratio = ColorContrast.Ratio(new RgbColor(fg.R, fg.G, fg.B), new RgbColor(bg.R, bg.G, bg.B));
        Assert.True(ratio >= 4.5, $"{context}: contrast {ratio:F2}:1 (< 4.5:1) fg={fg} bg={bg}");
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
}

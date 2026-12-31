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
using TextBlock = System.Windows.Controls.TextBlock;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>
/// Regression tests for Listening Room V4.1 PR 2/3 Studio workspace refinements:
/// default/compact/wide responsive layout, EQ | Original toolbar hierarchy,
/// prioritized output & active-layers summary, interactive EQ legend isolation,
/// ghost preset hover previews, and refined preset editor feedback/controls.
/// </summary>
[Collection(WpfCollection.Name)]
public class StudioWorkspaceTests(WpfThread wpf)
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
        Func<AppState, AutoEqController, MainWindow, Task> steps,
        double? width = 800,
        double? height = 700,
        OutputDevice? output = null) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-studio-");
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
                TrackTitle = "Midnight City",
                Artist = "M83",
                IsPlaying = true,
            };

            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName)
            {
                WatchingOutputForTesting = true,
                IgnoresRealCallsForTesting = true,
            };
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            if (output is not null) controller.SelectOutputForTesting(output);
            else controller.SelectOutputForTesting(Speakers);

            var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false };
            if (width.HasValue) window.Width = width.Value;
            if (height.HasValue) window.Height = height.Value;
            try
            {
                window.Show();
                state.ApoState = ApoState.Ready;
                await TestDialog.Idle();
                await steps(state, controller, window);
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
    public Task Default_compact_and_wide_layouts_fit_and_adapt_metrics() => Run(async (_, _, window) =>
    {
        // Default 800x700 window fits BrowsePanel and StatusLine cleanly without clipping.
        Assert.Equal(680, window.MinWidth);
        Assert.Equal(640, window.MinHeight);
        Assert.Equal(82.0, (double)window.Resources["CoverSize"]);
        Assert.Equal(72.0, (double)window.Resources["TileHeight"]);
        Assert.Equal(0, window.SideColumn.Width.Value);
        AssertBrowseFits(window, "default 800x700");

        // Compact 680x640 window switches to compact artwork/tile/title metrics and keeps all preset cards visible.
        window.Width = 680;
        window.Height = 640;
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.Equal(64.0, (double)window.Resources["CoverSize"]);
        Assert.Equal(60.0, (double)window.Resources["TileHeight"]);
        Assert.Equal(18.5, window.TrackTitleText.FontSize);
        Assert.Equal(0, window.SideColumn.Width.Value);
        AssertBrowseFits(window, "compact 680x640");

        // Wide 1366x728 layout switches to two-column split with larger tiles (deterministic even on 1024x768 CI displays).
        window.ApplyLayoutMode(1366, 728, 1.0);
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.True(window.SideColumn.Width.Value > 0);
        Assert.Equal(2, window.PresetGrid.Columns);
        Assert.Equal(112.0, (double)window.Resources["TileHeight"]);
        Assert.Equal(82.0, (double)window.Resources["CoverSize"]);
    });

    [Fact]
    public Task Default_window_constructor_targets_800x700_clamped_to_work_area() => Run((_, _, window) =>
    {
        var workArea = SystemParameters.WorkArea;
        double expectedWidth = workArea.Width > 0 ? Math.Min(800, Math.Max(680, workArea.Width - 24)) : 800;
        double expectedHeight = workArea.Height > 0 ? Math.Min(700, Math.Max(640, workArea.Height - 24)) : 700;
        Assert.Equal(expectedWidth, window.Width, 1);
        Assert.Equal(expectedHeight, window.Height, 1);
        return Task.CompletedTask;
    }, width: null, height: null);

    [Fact]
    public Task Toolbar_segmented_bypass_updates_states_calls_and_contrast_across_themes() => Run(async (state, controller, window) =>
    {
        controller.PickGenre(Genre.Rock);
        await TestDialog.Idle();

        Assert.True(window.BypassButton.IsEnabled);
        Assert.Equal("EQ", window.BypassActiveState);
        Assert.Equal(Visibility.Collapsed, window.BypassCallOutline.Visibility);

        var themes = new[] { VisualTheme.Graphite, VisualTheme.WarmSilver, VisualTheme.Pressing };
        var appearances = new[] { AppearanceMode.Light, AppearanceMode.Dark };

        foreach (var theme in themes)
        {
            foreach (var appearance in appearances)
            {
                state.Theme = theme;
                state.Appearance = appearance;
                await TestDialog.Idle();

                var bg = ResolveColor("AeBgBrush");
                AssertBrushPairContrast(window.EqSegmentText.Foreground, window.EqSegment.Background, bg, $"{theme}/{appearance} EQ segment");
                AssertBrushPairContrast(window.AssistantButton.Foreground, window.AssistantButton.Background, bg, $"{theme}/{appearance} AssistantButton");
            }
        }

        // Switch to Original (bypassed) and verify live Light <-> Dark contrast.
        Assert.True(controller.SetBypass(true));
        await TestDialog.Idle();
        Assert.Equal("Original", window.BypassActiveState);

        foreach (var appearance in appearances)
        {
            state.Appearance = appearance;
            await TestDialog.Idle();
            var bg = ResolveColor("AeBgBrush");
            AssertBrushPairContrast(window.OriginalSegmentText.Foreground, window.OriginalSegment.Background, bg, $"Original segment ({appearance})");
        }

        // Call pauses EQ without forgetting Original when call ends naturally.
        state.PauseForCalls = true;
        var call = new AudioContext(AudioContextKind.Call, "Call", "Microsoft Teams is using your microphone");
        controller.UpdateCallContext(call, TimeSpan.Zero);
        controller.UpdateCallContext(call, TimeSpan.FromSeconds(5));
        await TestDialog.Idle();
        Assert.True(state.InCall);
        Assert.False(window.BypassButton.IsEnabled);
        Assert.Equal(Visibility.Visible, window.BypassCallOutline.Visibility);
        Assert.Equal(" · Paused for call", window.OutputStatusText.Text);

        controller.UpdateCallContext(AudioContext.None, TimeSpan.FromSeconds(20));
        controller.UpdateCallContext(AudioContext.None, TimeSpan.FromSeconds(28));
        await TestDialog.Idle();
        Assert.False(state.InCall);
        Assert.True(window.BypassButton.IsEnabled);
        Assert.Equal(Visibility.Collapsed, window.BypassCallOutline.Visibility);
        Assert.Equal("Original", window.BypassActiveState);

        // Call + explicit Resume EQ clears Original and keeps EQ active after the call ends.
        controller.UpdateCallContext(call, TimeSpan.FromSeconds(40));
        controller.UpdateCallContext(call, TimeSpan.FromSeconds(45));
        await TestDialog.Idle();
        Assert.True(state.InCall);

        controller.OverrideCall();
        await TestDialog.Idle();
        Assert.False(state.InCall);
        Assert.Equal("EQ", window.BypassActiveState);
        Assert.Equal(Visibility.Collapsed, window.BypassCallOutline.Visibility);

        controller.UpdateCallContext(AudioContext.None, TimeSpan.FromSeconds(60));
        controller.UpdateCallContext(AudioContext.None, TimeSpan.FromSeconds(68));
        await TestDialog.Idle();
        Assert.Equal("EQ", window.BypassActiveState);
    });

    [Fact]
    public Task Output_summary_prioritizes_status_and_keeps_speakers_free_of_headphone_correction() => Run(async (state, controller, window) =>
    {
        // Unknown output hides the summary bar cleanly.
        state.Output = OutputDevice.Unknown;
        await TestDialog.Idle();
        Assert.Equal(Visibility.Collapsed, window.OutputSummaryBar.Visibility);

        // Long Bluetooth device name with headphone correction active at compact 680x640 width:
        // status suffix stays unclipped while device text truncates with ellipsis.
        controller.SelectOutputForTesting(LongHeadphones);
        controller.SetHeadphones(new HeadphoneSetting(TestCorrection, Amount: 1.0, Enabled: true));
        await TestDialog.Idle();
        window.UpdateLayout();

        Assert.Equal(Visibility.Visible, window.OutputSummaryBar.Visibility);
        Assert.Equal(LongHeadphones.Name, window.OutputDeviceText.Text);
        Assert.Equal(TextTrimming.CharacterEllipsis, window.OutputDeviceText.TextTrimming);
        Assert.Equal(" · Headphone correction on", window.OutputStatusText.Text);
        Assert.Equal(Visibility.Visible, window.OutputStatusText.Visibility);

        var statusBounds = window.OutputStatusText.TransformToAncestor(window.NowPlayingCard)
            .TransformBounds(new Rect(window.OutputStatusText.RenderSize));
        Assert.True(window.OutputStatusText.ActualWidth > 0);
        Assert.True(statusBounds.Right <= window.NowPlayingCard.ActualWidth,
            $"Output status suffix clipped: right={statusBounds.Right:F1} cardWidth={window.NowPlayingCard.ActualWidth:F1}");

        // Switching to speakers never shows headphone correction.
        controller.SelectOutputForTesting(Speakers);
        await TestDialog.Idle();
        Assert.Equal(Speakers.Name, window.OutputDeviceText.Text);
        Assert.DoesNotContain("Headphone correction", window.OutputStatusText.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Visibility.Collapsed, window.OutputStatusText.Visibility);

        // My Sound intensity appears on the active output summary when enabled.
        state.ProfileIntensity = 0.8;
        state.ProfileEnabled = true;
        state.ProfileWaits = false;
        await TestDialog.Idle();
        Assert.Equal(" · My Sound 80%", window.OutputStatusText.Text);
        Assert.Equal(Visibility.Visible, window.OutputStatusText.Visibility);

        // Original and diagnostic True 0 dB bypass take priority over layer status.
        Assert.True(controller.SetBypass(true));
        await TestDialog.Idle();
        Assert.Equal(" · Original", window.OutputStatusText.Text);

        state.TrueBypass = true;
        await TestDialog.Idle();
        Assert.Equal(" · True 0 dB bypass", window.OutputStatusText.Text);
    }, width: 680, height: 640);

    [Fact]
    public Task Interactive_legend_isolates_curves_non_destructively_and_hover_previews_presets() => Run(async (state, controller, window) =>
    {
        controller.PickGenre(Genre.Rock);
        await TestDialog.Idle();

        // Hovering an inactive preset shows its ghost curve; hovering the active preset does not.
        var rockButton = FindPresetTile(window.PresetGrid, "Rock");
        var jazzButton = FindPresetTile(window.PresetGrid, "Jazz");

        rockButton.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
        Assert.Null(window.MainEq.HoverGains);

        jazzButton.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
        Assert.NotNull(window.MainEq.HoverGains);
        Assert.Equal(state.GenrePresets.GainsFor(Genre.Jazz), window.MainEq.HoverGains);

        jazzButton.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
        Assert.Null(window.MainEq.HoverGains);

        // Enable My Sound dual-curve comparison and toggle legend layer isolation without altering EQ gains.
        var gainsBefore = state.Gains.ToArray();
        state.ProfileIntensity = 0.75;
        state.ProfileEnabled = true;
        state.AppliedGains = [5, 4, 2, 0, -1, 1, 2, 3, 4, 3];
        state.ShowDnaComparison = true;
        await TestDialog.Idle();

        Assert.Equal(Visibility.Visible, window.DnaToolbar.Visibility);
        Assert.Equal(EqCurveLayer.None, window.MainEq.IsolatedLayer);

        TestDialog.Invoke(window.DnaPresetLegend);
        await TestDialog.Idle();
        Assert.Equal(EqCurveLayer.Preset, window.MainEq.IsolatedLayer);
        Assert.Equal(1.0, window.DnaPresetLegend.Opacity);
        Assert.True(window.DnaAppliedLegend.Opacity < 0.6);
        Assert.Equal(gainsBefore, state.Gains);

        TestDialog.Invoke(window.DnaAppliedLegend);
        await TestDialog.Idle();
        Assert.Equal(EqCurveLayer.Applied, window.MainEq.IsolatedLayer);
        Assert.Equal(1.0, window.DnaAppliedLegend.Opacity);
        Assert.True(window.DnaPresetLegend.Opacity < 0.6);

        // Clicking the active layer again restores both curves.
        TestDialog.Invoke(window.DnaAppliedLegend);
        await TestDialog.Idle();
        Assert.Equal(EqCurveLayer.None, window.MainEq.IsolatedLayer);
        Assert.Equal(1.0, window.DnaPresetLegend.Opacity);
        Assert.Equal(1.0, window.DnaAppliedLegend.Opacity);

        // Hiding comparison resets any active isolation automatically.
        TestDialog.Invoke(window.DnaPresetLegend);
        Assert.Equal(EqCurveLayer.Preset, window.MainEq.IsolatedLayer);
        state.ShowDnaComparison = false;
        await TestDialog.Idle();
        Assert.Equal(EqCurveLayer.None, window.MainEq.IsolatedLayer);

        // Why panel legend also isolates and resets cleanly on close.
        TestDialog.Invoke(window.SongButton);
        await TestDialog.Idle();
        Assert.True(window.WhyPanel.IsOpen);
        TestDialog.Invoke(window.WhyBeforeLegend);
        await TestDialog.Idle();
        Assert.Equal(EqCurveLayer.Preset, window.MainEq.IsolatedLayer);

        TestDialog.Invoke(window.SongButton);
        await TestDialog.Idle();
        Assert.False(window.WhyPanel.IsOpen);
        Assert.Equal(EqCurveLayer.None, window.MainEq.IsolatedLayer);
    });

    [Fact]
    public Task Preset_editor_shows_kind_unsaved_badge_selected_band_controls_and_light_contrast() => Run(async (state, _, window) =>
    {
        // Open genre editor ("Edit Jazz") at 680x640 compact size.
        var editJazz = FindButtonByAutomationName(window.PresetGrid, "Edit Jazz");
        TestDialog.Invoke(editJazz);
        await TestDialog.Idle();
        window.UpdateLayout();

        Assert.Equal(Visibility.Visible, window.EditorPanel.Visibility);
        Assert.Equal("Genre preset · Auto stays on", window.EditorKindText.Text);
        Assert.Equal(Visibility.Collapsed, window.EditorUnsavedBadge.Visibility);
        Assert.Equal(Visibility.Visible, window.SelectedBandBar.Visibility);
        Assert.Equal("31 Hz", window.SelectedBandFreq.Text);
        Assert.Equal("Matches saved", window.SelectedBandSaved.Text);
        Assert.Equal(0, window.EditorScroll.ScrollableHeight);

        double startBand0 = DefaultPresets.For(Genre.Jazz).Gains[0];

        // Step selected band up twice (+1.0 dB) and down once (-0.5 dB -> net +0.5 dB).
        TestDialog.Invoke(window.BandUpButton);
        TestDialog.Invoke(window.BandUpButton);
        await TestDialog.Idle();
        Assert.Equal(Visibility.Visible, window.EditorUnsavedBadge.Visibility);
        Assert.StartsWith("Saved ", window.SelectedBandSaved.Text, StringComparison.Ordinal);

        TestDialog.Invoke(window.BandDownButton);
        await TestDialog.Idle();
        var band0Slider = TestDialog.Descendants(window.SliderGrid).OfType<Slider>().First();
        Assert.Equal(startBand0 + 0.5, band0Slider.Value, 2);

        // Zero button resets the selected band to 0 dB.
        TestDialog.Invoke(window.BandZeroButton);
        await TestDialog.Idle();
        Assert.Equal(0, band0Slider.Value, 2);
        Assert.Equal("0 dB", window.SelectedBandValue.Text);
        Assert.False(window.BandZeroButton.IsEnabled);

        // Live Light theme switch while editor is open preserves readable contrast on badges and SelectedBandBar.
        state.Appearance = AppearanceMode.Light;
        await TestDialog.Idle();
        var lightBg = ResolveColor("AeSurfaceBrush");
        AssertBrushPairContrast(window.EditorKindText.Foreground, ResolveBrush("AeCtrlBgBrush"), lightBg, "EditorKindBadge (Light)");
        AssertBrushPairContrast(window.SelectedBandFreq.Foreground, window.SelectedBandBar.Background, lightBg, "SelectedBandFreq (Light)");
        AssertBrushPairContrast(window.SelectedBandValue.Foreground, window.SelectedBandBar.Background, lightBg, "SelectedBandValue (Light)");
        AssertBrushPairContrast(window.SelectedBandSaved.Foreground, window.SelectedBandBar.Background, lightBg, "SelectedBandSaved (Light)");

        // Reset to original clears the unsaved indicator.
        TestDialog.Invoke(window.EditorResetButton);
        await TestDialog.Idle();
        Assert.Equal(Visibility.Collapsed, window.EditorUnsavedBadge.Visibility);
        Assert.Equal("Matches saved", window.SelectedBandSaved.Text);

        // Cancel and check Default vs New preset kind labels.
        var cancel = window.EditorActions.Children.OfType<Button>().Single(b => Equals(b.Content, "Cancel"));
        TestDialog.Invoke(cancel);
        await TestDialog.Idle();

        var editDefault = FindButtonByAutomationName(window.CustomGrid, "Edit Default");
        TestDialog.Invoke(editDefault);
        await TestDialog.Idle();
        Assert.Equal("Default · Auto stays on", window.EditorKindText.Text);
        TestDialog.Invoke(cancel);
        await TestDialog.Idle();

        var newPreset = FindButtonByAutomationName(window.CustomGrid, "New preset");
        TestDialog.Invoke(newPreset);
        await TestDialog.Idle();
        Assert.Equal("Personal preset · Auto off", window.EditorKindText.Text);
        TestDialog.Invoke(cancel);
        await TestDialog.Idle();
    }, width: 680, height: 640);

    private static void AssertBrowseFits(MainWindow window, string context)
    {
        window.UpdateLayout();
        var browse = window.BrowsePanel.TransformToAncestor(window.Body).TransformBounds(new Rect(window.BrowsePanel.RenderSize));
        var status = window.StatusLine.TransformToAncestor(window.Body).TransformBounds(new Rect(window.StatusLine.RenderSize));
        Assert.True(browse.Bottom <= status.Top + 1, $"{context}: BrowsePanel bottom {browse.Bottom:F1} overlaps StatusLine top {status.Top:F1}.");
        Assert.True(status.Bottom <= window.Body.ActualHeight + 1, $"{context}: StatusLine bottom {status.Bottom:F1} exceeds Body height {window.Body.ActualHeight:F1}.");
    }

    private static Button FindPresetTile(DependencyObject root, string name) =>
        TestDialog.Descendants(root).OfType<Button>().First(b => AutomationProperties.GetName(b) == name);

    private static Button FindButtonByAutomationName(DependencyObject root, string name) =>
        TestDialog.Descendants(root).OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);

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

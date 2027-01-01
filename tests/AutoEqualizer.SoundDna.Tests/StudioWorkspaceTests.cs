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
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Learning;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>
/// Regression tests for Listening Room V4.1 PR 2/3 Studio workspace refinements:
/// default/compact/wide responsive layout with contextual banners and scrolling,
/// idempotent EQ | Original toolbar hierarchy, prioritized output & active-layers summary,
/// interactive EQ legend isolation, plot-bounded ghost preset hover previews,
/// fractional preset precision preservation, and accurate editor Auto mode descriptions.
/// </summary>
[Collection(WpfCollection.Name)]
public class StudioWorkspaceTests(WpfThread wpf)
{
    private static readonly OutputDevice LongHeadphones = new(
        Guid.NewGuid(),
        "Sony WH-1000XM5 Wireless Noise Cancelling Headphones Stereo Hands-Free Audio",
        OutputStatus.Registered);

    private static readonly OutputDevice JblHeadphones = new(
        Guid.NewGuid(),
        "Headphones (JBL TUNE520BT)",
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
            controller.SelectOutputForTesting(output ?? Speakers);

            var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false };
            if (width.HasValue) window.Width = width.Value;
            if (height.HasValue) window.Height = height.Value;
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
    public Task Presets_reflow_without_moving_the_graph_in_a_small_window() => Run(async (_, _, window, _) =>
    {
        // All presets makes the window taller, as far as the screen allows, and leaves what's above alone.
        window.Height = 640;
        await TestDialog.Idle();
        var (height, top, before) = (window.MainEq.ActualHeight, window.Top, window.ActualHeight);
        double EqTop() => window.EqCard.TransformToAncestor(window.Body).Transform(new Point()).Y;
        double eqTop = EqTop();
        TestDialog.Invoke(window.CatalogToggle);
        await TestDialog.Idle();
        Assert.Equal(height, window.MainEq.ActualHeight, 1);
        Assert.Equal(eqTop, EqTop(), 1);
        Assert.True(window.ActualHeight > before + 40);
        Assert.True(window.Top <= top);
        Assert.True(window.Top + window.ActualHeight <= SystemParameters.WorkArea.Bottom + 1);
        Assert.True(window.BrowsePanel.ScrollableHeight < 1 || window.ActualHeight >= SystemParameters.WorkArea.Height - 1);
        AssertBrowseFits(window, "all presets");
        TestDialog.Invoke(window.CatalogToggle);
        await TestDialog.Idle();
        Assert.Equal(before, window.ActualHeight, 1);
        Assert.Equal(top, window.Top, 1);
        Assert.Equal(height, window.MainEq.ActualHeight, 1);
        TestDialog.Invoke(window.CatalogToggle);
        await TestDialog.Idle();
        window.Width = 1640;
        window.Height = 850;
        await TestDialog.Idle();
        Assert.True(window.PresetSplitter.IsVisible);
        var splitter = (System.Windows.Automation.Provider.ITransformProvider)
            new System.Windows.Automation.Peers.GridSplitterAutomationPeer(window.PresetSplitter);
        double narrowCard = 0;
        foreach (var width in new[] { 100, 380, 450, 870, 270 })
        {
            splitter.Move(window.SideColumn.ActualWidth - width, 0);
            await TestDialog.Idle();
            Assert.Equal(2, window.PresetGrid.Columns);
            Assert.Equal(2, window.CustomGrid.Columns);
            if (width < 300)
            {
                // The other end: a quarter of the window, or what the heading needs.
                Assert.Equal(window.SideColumn.MinWidth, window.SideColumn.ActualWidth, 0);
                Assert.InRange(window.SideColumn.MinWidth, 340, Math.Max(341, window.Body.ActualWidth / 4 + 1));
            }
            var card = TestDialog.Descendants(window.PresetGrid).OfType<Button>().First();
            // Two cards fill the column, or grow until two rows fill its height.
            double across = 2 * card.ActualWidth + card.Margin.Right;
            double down = window.CatalogHeader.ActualHeight + 14 + 2 * (card.ActualHeight + 10);
            Assert.True(across <= window.BrowsePanel.ActualWidth - 12);
            Assert.True(card.ActualHeight < 137 || down <= window.BrowsePanel.ActualHeight + 1);
            Assert.True(across >= window.BrowsePanel.ActualWidth - 36 || down >= window.BrowsePanel.ActualHeight - 4);
            if (width == 870)
            {
                // The divider stops at half and half, or a little before in a narrow window to keep the EQ readable.
                double body = window.Body.ActualWidth;
                double half = Math.Min(body / 2, body - 480);
                Assert.InRange(window.SideColumn.ActualWidth, half - 5, half + 1);
                Assert.True(card.ActualHeight > narrowCard + 10);
            }
            if (width == 380) narrowCard = card.ActualHeight;
            Assert.Equal(card.ActualHeight, card.ActualWidth, 0);
            Assert.True(window.MainEq.ActualWidth > 400);
            Assert.Equal(10, window.EqCard.Margin.Right);
            for (int view = 0; view < 2; view++)
            {
                Rect HeaderBounds(FrameworkElement element) =>
                    element.TransformToAncestor(window.CatalogHeader).TransformBounds(new Rect(element.RenderSize));
                var title = HeaderBounds(window.BrowseHeading);
                var toggle = HeaderBounds(window.CatalogToggle);
                var create = HeaderBounds(window.QuickNewPreset);
                Assert.False(title.IntersectsWith(toggle));
                Assert.False(title.IntersectsWith(create));
                Assert.False(create.IntersectsWith(toggle));
                Assert.True(title.Right + 8 <= create.Left);
                Assert.True(create.Right + 6 <= toggle.Left);
                Assert.True(Math.Abs(title.Top + title.Height / 2 - toggle.Top - toggle.Height / 2) <= 2);
                Assert.True(toggle.Right <= window.CatalogHeader.ActualWidth + 1);
                TestDialog.Invoke(window.CatalogToggle);
                await TestDialog.Idle();
            }
        }
    });

    [Fact]
    public Task Auto_by_genre_switches_and_lights_up_with_the_theme() => Run(async (state, _, window, _) =>
    {
        var pill = window.AutoGenreToggle;
        var glow = (UIElement)pill.Template.FindName("PART_Glow", pill);
        var on = (UIElement)pill.Template.FindName("PART_On", pill);
        state.AutoMode = false;
        await TestDialog.Idle();
        Assert.False(pill.IsChecked);
        var peer = (System.Windows.Automation.Provider.IToggleProvider)
            new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(pill);
        peer.Toggle();
        Assert.True(state.AutoMode);

        window.Activate();
        Assert.True(pill.Focus());
        Assert.True(pill.IsLit);
        await Task.Delay(250);
        await TestDialog.Idle();
        Assert.Equal(1, glow.Opacity, 2);
        Assert.Equal(1, on.Opacity, 2);
        Assert.Equal(ThemeManager.ToMediaColor(ThemeManager.Current.Accent),
            ((System.Windows.Media.Effects.DropShadowEffect)glow.Effect).Color);
        window.SettingsButton.Focus();
        Assert.False(pill.IsLit);
    });

    [Fact]
    public Task Default_compact_and_wide_layouts_fit_and_adapt_metrics() => Run(async (_, _, window, _) =>
    {
        // Default 800x700 window fits BrowsePanel and StatusLine cleanly without clipping or scrolling.
        Assert.Equal(680, window.MinWidth);
        Assert.Equal(640, window.MinHeight);
        Assert.Equal(82.0, (double)window.Resources["CoverSize"]);
        Assert.Equal(72.0, (double)window.Resources["TileHeight"]);
        Assert.Equal(0, window.SideColumn.Width.Value);
        Assert.Equal(0, window.BrowsePanel.ScrollableHeight);
        AssertBrowseFits(window, "default 800x700");

        // Compact 680x640 window switches to compact artwork/tile/title metrics and keeps all preset cards visible.
        window.Width = 680;
        window.Height = 640;
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.Equal(64.0, (double)window.Resources["CoverSize"]);
        Assert.Equal(58.0, (double)window.Resources["TileHeight"]);
        Assert.Equal(19, window.TrackTitleText.FontSize);
        Assert.Equal(4, window.FavoriteStrip.Children.Count);
        Assert.Equal(0, window.SideColumn.Width.Value);
        AssertBrowseFits(window, "compact 680x640");

        // Title bar order: Overlay, Lounge, Settings.
        double Left(FrameworkElement element) => element.TransformToAncestor(window.StudioToolbar).Transform(new Point()).X;
        Assert.True(Left(window.OverlayModeButton) < Left(window.LoungeButton));
        Assert.True(Left(window.LoungeButton) < Left(window.SettingsButton));

        // Wide 1366x728 layout switches to two-column split with larger tiles (deterministic even on 1024x768 CI displays).
        window.ApplyLayoutMode(1366, 728, 1.0);
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.True(window.SideColumn.Width.Value > 0);
        Assert.Equal(2, window.PresetGrid.Columns);
        Assert.True((double)window.Resources["TileHeight"] >= 136.0);
        Assert.Equal(10, window.NowPlayingCard.Padding.Left);
        Assert.Equal(10, window.NowPlayingCard.Padding.Right);
        Assert.Equal(10, window.StatusLine.Margin.Left);
        Assert.Equal(82.0, (double)window.Resources["CoverSize"]);
    });

    [Fact]
    public Task Default_window_constructor_targets_800x700_clamped_to_work_area() => Run((_, _, window, _) =>
    {
        var workArea = SystemParameters.WorkArea;
        double expectedWidth = workArea.Width > 0 ? Math.Min(800, Math.Max(680, workArea.Width - 24)) : 800;
        double expectedHeight = workArea.Height > 0 ? Math.Min(700, Math.Max(640, workArea.Height - 24)) : 700;
        Assert.Equal(expectedWidth, window.Width, 1);
        Assert.Equal(expectedHeight, window.Height, 1);
        return Task.CompletedTask;
    }, width: null, height: null);

    [Fact]
    public Task Contextual_banners_and_extra_personal_presets_keep_controls_unclipped_and_reachable() => Run(async (state, controller, window, _) =>
    {
        // 1. Default 800x700 with connected JBL Tune 520BT headphone recommendation banner visible:
        // adapts to compact metrics so all personal preset cards and New preset fit completely without clipping.
        Assert.True(window.HeadphoneBanner.IsVisible);
        Assert.Equal(58.0, (double)window.Resources["TileHeight"]);
        Assert.Equal(64.0, (double)window.Resources["CoverSize"]);
        AssertBrowseFits(window, "800x700 with HeadphoneBanner");
        AssertNewPresetReachable(window, "800x700 with HeadphoneBanner", requireNoScroll: true);

        // Dismissing the headphone banner restores full spacious 800x700 metrics automatically.
        TestDialog.Invoke(window.HeadphonesLater);
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.False(window.HeadphoneBanner.IsVisible);
        Assert.Equal(72.0, (double)window.Resources["TileHeight"]);
        Assert.Equal(82.0, (double)window.Resources["CoverSize"]);
        Assert.Equal(0, window.BrowsePanel.ScrollableHeight);
        AssertBrowseFits(window, "800x700 after dismissing HeadphoneBanner");

        // 2. Default 800x700 with Equalizer APO setup warning banner visible.
        state.ApoState = ApoState.NotInstalled;
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.True(window.ApoBanner.IsVisible);
        AssertBrowseFits(window, "800x700 with ApoBanner");
        AssertNewPresetReachable(window, "800x700 with ApoBanner", requireNoScroll: false);
        state.ApoState = ApoState.Ready;
        await TestDialog.Idle();

        // 3. Default 800x700 with My Sound learning suggestion card visible.
        var id = JblHeadphones.EndpointId!.Value;
        controller.Learning.SetEnabled(true);
        for (int i = 0; i < 3; i++)
            controller.Learning.PresetSaved(id, Genre.Rock, new double[10], [2, 2, 2, 0, 0, 0, 0, 0, 0, 0]);
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.True(window.PreferenceCard.IsVisible);
        Assert.False(window.StatusLine.IsVisible);
        var browseRect = window.BrowsePanel.TransformToAncestor(window.Body)
            .TransformBounds(new Rect(window.BrowsePanel.RenderSize));
        Assert.True(browseRect.Bottom <= window.Body.ActualHeight + 1,
            $"800x700 with PreferenceCard: BrowsePanel bottom {browseRect.Bottom:F1} exceeds Body height {window.Body.ActualHeight:F1}.");
        AssertNewPresetReachable(window, "800x700 with PreferenceCard", requireNoScroll: false);
        controller.Learning.Hide();
        await TestDialog.Idle();

        // 4. Multiple personal presets (2 rows in CustomGrid): BrowsePanel stays bounded above StatusLine and scrolls to New preset.
        for (int i = 1; i <= 6; i++)
            state.Customs.Add(new CustomPreset($"Personal {i}", [1, 0, 0, 0, 0, 0, 0, 0, 0, 1]));
        await TestDialog.Idle();
        window.UpdateLayout();
        AssertBrowseFits(window, "800x700 with 7 custom presets");
        AssertNewPresetReachable(window, "800x700 with 7 custom presets", requireNoScroll: false);

        // 5. Compact 680x640 with contextual banner and multiple custom presets keeps EQ >= 110 px and New preset reachable via scroll.
        state.ApoState = ApoState.NotInstalled;
        window.Width = 680;
        window.Height = 640;
        await TestDialog.Idle();
        window.UpdateLayout();
        AssertBrowseFits(window, "680x640 with ApoBanner and 7 custom presets");
        Assert.True(window.EqCard.ActualHeight >= 110, $"EqCard shrunk to {window.EqCard.ActualHeight:F1} px.");
        AssertNewPresetReachable(window, "680x640 with ApoBanner and 7 custom presets", requireNoScroll: false);
        state.ApoState = ApoState.Ready;
        await TestDialog.Idle();

        // 6. Simulated 150% Windows text scaling enters compact mode and keeps BrowsePanel bounded.
        window.ApplyLayoutMode(800 / 1.5, 700 / 1.5, 1.5);
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.Equal(58.0, (double)window.Resources["TileHeight"]);
        Assert.False(double.IsPositiveInfinity(window.BrowsePanel.MaxHeight));

        // 7. Wide 1366x728 moves BrowsePanel to the right column with unrestricted scrolling height.
        window.ApplyLayoutMode(1366, 728, 1.0);
        await TestDialog.Idle();
        window.UpdateLayout();
        Assert.True(window.SideColumn.Width.Value > 0);
        Assert.True(double.IsPositiveInfinity(window.BrowsePanel.MaxHeight));
    }, width: 800, height: 700, output: JblHeadphones);

    [Fact]
    public Task Toolbar_segmented_bypass_is_idempotent_handles_calls_and_preserves_contrast_across_themes() => Run(async (state, controller, window, _) =>
    {
        controller.PickGenre(Genre.Rock);
        await WaitForApplied(controller);

        Assert.True(window.BypassButton.IsEnabled);
        Assert.Equal("EQ", window.BypassActiveState);
        Assert.Equal(Visibility.Collapsed, window.BypassCallOutline.Visibility);

        // Explicitly idempotent segment interaction:
        // clicking EQ while EQ is active keeps EQ active; clicking Original switches once and stays Original on repeat.
        TestDialog.Invoke(window.EqSegmentButton);
        await TestDialog.Idle();
        Assert.Equal("EQ", window.BypassActiveState);
        Assert.False(state.Bypassed);

        TestDialog.Invoke(window.OriginalSegmentButton);
        await TestDialog.Idle();
        Assert.Equal("Original", window.BypassActiveState);
        Assert.True(state.Bypassed);

        TestDialog.Invoke(window.OriginalSegmentButton);
        await TestDialog.Idle();
        Assert.Equal("Original", window.BypassActiveState);
        Assert.True(state.Bypassed);

        TestDialog.Invoke(window.EqSegmentButton);
        await TestDialog.Idle();
        Assert.Equal("EQ", window.BypassActiveState);
        Assert.False(state.Bypassed);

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
    public Task Output_summary_prioritizes_status_and_keeps_speakers_free_of_headphone_correction() => Run(async (state, controller, window, _) =>
    {
        // Unknown output hides the summary bar cleanly.
        state.Output = OutputDevice.Unknown;
        await TestDialog.Idle();
        Assert.Equal(Visibility.Collapsed, window.OutputSummaryBar.Visibility);

        // Long Bluetooth device name with headphone correction active at compact 680x640 width:
        // status suffix stays unclipped while device text truncates with ellipsis.
        controller.SelectOutputForTesting(LongHeadphones);
        controller.SetHeadphones(new HeadphoneSetting(TestCorrection, Amount: 1.0, Enabled: true));
        await WaitForApplied(controller);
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
        await WaitForApplied(controller);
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
    public Task Interactive_legend_isolates_curves_non_destructively_and_hover_previews_presets() => Run(async (state, controller, window, _) =>
    {
        controller.PickGenre(Genre.Rock);
        await WaitForApplied(controller);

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
        await TestDialog.Idle();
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
    public Task Hover_preview_keeps_studio_scale_clips_to_plot_and_never_changes_audio() => Run(async (state, controller, window, folder) =>
    {
        // Use a gentle ±6 dB active preset with My Sound comparison to verify Studio keeps the ±12 dB scale.
        var gentle = new CustomPreset("Gentle", [1, 1.5, 0.5, 0, -0.5, 0, 0.5, 1, 1.5, 1]);
        var extremeHigh = new CustomPreset("Extreme High", [12, 12, 10, 6, 0, 0, 4, 8, 12, 12]);
        var extremeLow = new CustomPreset("Extreme Low", [-12, -12, -10, -6, 0, 0, -4, -8, -12, -12]);
        var normal = new CustomPreset("Normal", [2, 1, 0, -1, 0, 1, 2, 1, 0, 1]);
        state.Customs.Add(gentle);
        state.Customs.Add(extremeHigh);
        state.Customs.Add(extremeLow);
        state.Customs.Add(normal);
        controller.PickCustom(gentle);
        await WaitForApplied(controller);

        state.ProfileIntensity = 0.7;
        state.ProfileEnabled = true;
        state.AppliedGains = [2, 2.5, 1, 0, -1, 0, 1, 2, 2.5, 2];
        state.ShowDnaComparison = true;
        await TestDialog.Idle();
        window.UpdateLayout();

        var apoPath = Path.Combine(folder, ApoConfig.PresetFileName);
        var apoBefore = File.Exists(apoPath) ? File.ReadAllText(apoPath) : "";
        var gainsBefore = state.Gains.ToArray();

        Assert.Equal(12.0, window.MainEq.DisplayRange);

        var highBtn = FindPresetTile(window.CustomGrid, "Extreme High");
        var lowBtn = FindPresetTile(window.CustomGrid, "Extreme Low");
        var normalBtn = FindPresetTile(window.CustomGrid, "Normal");

        // Test across Dark and Light themes, Reduced and Off motion, and compact/default/wide layouts.
        var checks = new (AppearanceMode Appearance, MotionMode Motion, double W, double H)[]
        {
            (AppearanceMode.Dark, MotionMode.Reduced, 800, 700),
            (AppearanceMode.Light, MotionMode.Off, 680, 640),
            (AppearanceMode.Dark, MotionMode.Reduced, 1366, 728),
        };

        foreach (var (appearance, motion, w, h) in checks)
        {
            state.Appearance = appearance;
            state.Motion = motion;
            window.Width = w;
            window.Height = h;
            await TestDialog.Idle();
            window.UpdateLayout();

            // +12 dB hover preview keeps the shared ±12 dB scale and stays strictly inside plot bounds.
            highBtn.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
            await TestDialog.Idle();
            Assert.Equal(12.0, window.MainEq.DisplayRange);
            AssertGhostContained(window.MainEq, $"+12 dB preview ({appearance}, {w}x{h})");

            // -12 dB hover preview also stays strictly inside plot bounds.
            lowBtn.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
            await TestDialog.Idle();
            Assert.Equal(12.0, window.MainEq.DisplayRange);
            AssertGhostContained(window.MainEq, $"-12 dB preview ({appearance}, {w}x{h})");

            // Alternating directly from an extreme preset to a normal preset avoids jarring scale jumps.
            normalBtn.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
            await TestDialog.Idle();
            Assert.Equal(12.0, window.MainEq.DisplayRange);
            AssertGhostContained(window.MainEq, $"alternating normal preview ({appearance}, {w}x{h})");

            // Leaving hover keeps the ±12 dB scale and clears ghost bounds.
            normalBtn.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
            await TestDialog.Idle();
            Assert.Null(window.MainEq.HoverGains);
            Assert.Null(window.MainEq.LastGhostBounds);
            Assert.Equal(12.0, window.MainEq.DisplayRange);
        }

        // Keyboard focus preview & focus loss also expand and restore cleanly.
        highBtn.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, highBtn) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
        await TestDialog.Idle();
        Assert.Equal(12.0, window.MainEq.DisplayRange);
        AssertGhostContained(window.MainEq, "keyboard focus +12 dB preview");

        highBtn.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, highBtn, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        await TestDialog.Idle();
        Assert.Null(window.MainEq.HoverGains);
        Assert.Equal(12.0, window.MainEq.DisplayRange);

        // Hover and keyboard previews are strictly visual-only: APO config and applied gains never change.
        Assert.Equal(gainsBefore, state.Gains);
        Assert.Equal(apoBefore, File.Exists(apoPath) ? File.ReadAllText(apoPath) : "");
    });

    [Fact]
    public Task Preset_editor_preserves_fractional_values_across_custom_genre_and_learned_edits() => Run(async (state, controller, window, _) =>
    {
        // 1. Custom preset with positive and negative fractional gains.
        double[] customFractional = [4.2, 3.3, -1.7, 0.4, -2.8, 1.1, 0, -0.6, 2.9, -4.4];
        var custom = new CustomPreset("Studio Detail", customFractional);
        state.Customs.Add(custom);
        await TestDialog.Idle();

        var editCustom = FindButtonByAutomationName(window.CustomGrid, "Edit Studio Detail");
        TestDialog.Invoke(editCustom);
        await TestDialog.Idle();

        Assert.NotNull(state.PreviewGains);
        Assert.Equal(customFractional, state.PreviewGains!);
        Assert.Equal("+4.2 dB", window.SelectedBandValue.Text);
        Assert.Equal("Matches saved", window.SelectedBandSaved.Text);
        Assert.Equal(Visibility.Collapsed, window.EditorUnsavedBadge.Visibility);

        // Saving without changes preserves every exact fractional value.
        TestDialog.Invoke(window.EditorSaveButton);
        await TestDialog.Idle();
        Assert.Equal(customFractional, state.Customs.Single(c => c.Name == "Studio Detail").Gains);

        // Editing only Band 0 updates Band 0 while preserving all 9 untouched fractional bands.
        TestDialog.Invoke(FindButtonByAutomationName(window.CustomGrid, "Edit Studio Detail"));
        await TestDialog.Idle();
        TestDialog.Invoke(window.BandUpButton);
        await TestDialog.Idle();
        Assert.Equal(Visibility.Visible, window.EditorUnsavedBadge.Visibility);
        Assert.Equal(4.7, state.PreviewGains![0], 3);
        TestDialog.Invoke(window.BandDownButton);
        await TestDialog.Idle();
        Assert.Equal(customFractional, state.PreviewGains!);
        Assert.Equal(Visibility.Collapsed, window.EditorUnsavedBadge.Visibility);
        TestDialog.Invoke(window.BandUpButton);
        await TestDialog.Idle();

        TestDialog.Invoke(window.EditorSaveButton);
        await TestDialog.Idle();
        var afterOneEdit = state.Customs.Single(c => c.Name == "Studio Detail").Gains;
        Assert.Equal(4.7, afterOneEdit[0], 3);
        for (int i = 1; i < EqBands.Count; i++)
            Assert.Equal(customFractional[i], afterOneEdit[i], 3);

        // 2. Genre preset with fractional gains survives untouched open/save and single-band edits.
        double[] genreFractional = [2.4, -1.3, 0.7, -0.2, 1.6, -2.1, 3.8, -0.9, 1.2, -3.4];
        Assert.True(controller.SaveGenrePreset(Genre.Jazz, genreFractional));
        await TestDialog.Idle();

        TestDialog.Invoke(FindButtonByAutomationName(window.PresetGrid, "Edit Jazz"));
        await TestDialog.Idle();
        Assert.Equal(genreFractional, state.PreviewGains!);
        Assert.Equal(Visibility.Collapsed, window.EditorUnsavedBadge.Visibility);

        TestDialog.Invoke(window.EditorSaveButton);
        await TestDialog.Idle();
        Assert.Equal(genreFractional, state.GenrePresets.GainsFor(Genre.Jazz));

        // 3. Calibrated Sound DNA output with learned fractional offsets:
        // opening an unedited genre preset preserves exact learned draft values without marking Unsaved,
        // and saving untouched never bakes per-output learned offsets into the shared genre preset.
        controller.RunCalibration(session =>
            Assert.True(session.Save(new SoundProfile(1, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), 0.7)));
        var outputId = Speakers.EndpointId!.Value;
        controller.Learning.SetEnabled(true);
        for (int i = 0; i < 3; i++)
            controller.Learning.PresetSaved(outputId, Genre.Rock, new double[10], [2, 2, 2, 0, 0, 0, 0, 0, 0, 0]);
        controller.Learning.Answer(LearningScope.AllGenres);
        controller.Learning.Hide();
        await TestDialog.Idle();

        var shippedAcoustic = DefaultPresets.For(Genre.Acoustic).Gains.ToArray();
        var expectedDraftStart = controller.Draft(Genre.Acoustic, state.GenrePresets.GainsFor(Genre.Acoustic)).Start;
        Assert.Contains(expectedDraftStart, g => Math.Abs(g * 2 - Math.Round(g * 2)) > 0.01); // Confirms fractional learned draft.

        TestDialog.Invoke(FindButtonByAutomationName(window.PresetGrid, "Edit Acoustic"));
        await TestDialog.Idle();
        Assert.Equal(expectedDraftStart, state.PreviewGains!);
        Assert.Equal(Visibility.Collapsed, window.EditorUnsavedBadge.Visibility);

        TestDialog.Invoke(window.EditorSaveButton);
        await TestDialog.Idle();
        Assert.Equal(shippedAcoustic, state.GenrePresets.GainsFor(Genre.Acoustic));

        // Editing only band 9 (16 kHz) updates band 9 while keeping the learned low-end bands unbaked in the shared preset.
        TestDialog.Invoke(FindButtonByAutomationName(window.PresetGrid, "Edit Acoustic"));
        await TestDialog.Idle();
        var band9 = TestDialog.Descendants(window.SliderGrid).OfType<Slider>().Last();
        band9.Value = shippedAcoustic[9] + 1.0;
        await TestDialog.Idle();
        Assert.Equal(Visibility.Visible, window.EditorUnsavedBadge.Visibility);

        TestDialog.Invoke(window.EditorSaveButton);
        await TestDialog.Idle();
        var savedAcoustic = state.GenrePresets.GainsFor(Genre.Acoustic);
        Assert.Equal(shippedAcoustic[9] + 1.0, savedAcoustic[9], 3);
        for (int i = 0; i < 9; i++)
            Assert.Equal(shippedAcoustic[i], savedAcoustic[i], 3);
    });

    [Fact]
    public Task Editor_auto_mode_copy_matches_controller_behavior_with_auto_on_and_off() => Run(async (state, _, window, _) =>
    {
        foreach (var initialAuto in new[] { true, false })
        {
            // Genre editor preserves existing Auto state whether on or off.
            state.AutoMode = initialAuto;
            await TestDialog.Idle();
            TestDialog.Invoke(FindButtonByAutomationName(window.PresetGrid, "Edit Jazz"));
            await TestDialog.Idle();
            Assert.Equal("Genre preset · Auto unchanged", window.EditorKindText.Text);
            Assert.Contains("Auto stays as it is", window.EditorHint.Text);
            TestDialog.Invoke(window.EditorSaveButton);
            await TestDialog.Idle();
            Assert.Equal(initialAuto, state.AutoMode);

            // Default preset editor preserves existing Auto state whether on or off.
            state.AutoMode = initialAuto;
            await TestDialog.Idle();
            TestDialog.Invoke(FindButtonByAutomationName(window.CustomGrid, "Edit Default"));
            await TestDialog.Idle();
            Assert.Equal("Default preset · Auto unchanged", window.EditorKindText.Text);
            Assert.Contains("Auto stays as it is", window.EditorHint.Text);
            TestDialog.Invoke(window.EditorSaveButton);
            await TestDialog.Idle();
            Assert.Equal(initialAuto, state.AutoMode);
        }

        // Personal preset creation/save turns Auto off and says so accurately.
        state.AutoMode = true;
        await TestDialog.Idle();
        TestDialog.Invoke(FindButtonByAutomationName(window.CustomGrid, "New preset"));
        await TestDialog.Idle();
        Assert.Equal("Personal preset · Turns Auto off", window.EditorKindText.Text);
        Assert.Contains("turns Auto off", window.EditorHint.Text);
        TestDialog.Invoke(window.EditorSaveButton);
        await TestDialog.Idle();
        Assert.False(state.AutoMode);
    });

    [Fact]
    public Task Preset_editor_shows_kind_unsaved_badge_selected_band_controls_and_light_contrast() => Run(async (state, _, window, _) =>
    {
        // Open genre editor ("Edit Jazz") at 680x640 compact size.
        var editJazz = FindButtonByAutomationName(window.PresetGrid, "Edit Jazz");
        TestDialog.Invoke(editJazz);
        await TestDialog.Idle();
        window.UpdateLayout();

        Assert.Equal(Visibility.Visible, window.EditorPanel.Visibility);
        Assert.Equal("Genre preset · Auto unchanged", window.EditorKindText.Text);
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
        Assert.Equal("Default preset · Auto unchanged", window.EditorKindText.Text);
        TestDialog.Invoke(cancel);
        await TestDialog.Idle();

        var newPreset = FindButtonByAutomationName(window.CustomGrid, "New preset");
        TestDialog.Invoke(newPreset);
        await TestDialog.Idle();
        Assert.Equal("Personal preset · Turns Auto off", window.EditorKindText.Text);
        TestDialog.Invoke(cancel);
        await TestDialog.Idle();
    }, width: 680, height: 640);

    private static async Task WaitForApplied(AutoEqController controller)
    {
        await TestDialog.Until(() => !controller.IsApplyRetryPending && !controller.IsGlideActive, "pending APO apply");
        await TestDialog.Idle();
    }

    private static void AssertGhostContained(EqVisualizer eq, string context)
    {
        var plot = eq.PlotBounds;
        var ghost = eq.LastGhostBounds;
        Assert.NotNull(ghost);
        Assert.True(ghost!.Value.Top >= 0, $"{context}: ghost curve escaped above EqVisualizer (Top={ghost.Value.Top:F1}).");
        Assert.True(ghost.Value.Top >= plot.Top - 5.5, $"{context}: ghost Top {ghost.Value.Top:F1} exceeded plot top {plot.Top:F1}.");
        Assert.True(ghost.Value.Bottom <= plot.Bottom + 5.5, $"{context}: ghost Bottom {ghost.Value.Bottom:F1} exceeded plot bottom {plot.Bottom:F1}.");
        Assert.True(ghost.Value.Bottom <= eq.ActualHeight, $"{context}: ghost escaped below EqVisualizer ({ghost.Value.Bottom:F1} > {eq.ActualHeight:F1}).");
    }

    private static void AssertBrowseFits(MainWindow window, string context)
    {
        window.UpdateLayout();
        var browse = window.BrowsePanel.TransformToAncestor(window.Body).TransformBounds(new Rect(window.BrowsePanel.RenderSize));
        var status = window.StatusLine.TransformToAncestor(window.Body).TransformBounds(new Rect(window.StatusLine.RenderSize));
        Assert.True(browse.Bottom <= status.Top + 1, $"{context}: BrowsePanel bottom {browse.Bottom:F1} overlaps StatusLine top {status.Top:F1}.");
        Assert.True(status.Bottom <= window.Body.ActualHeight + 1, $"{context}: StatusLine bottom {status.Bottom:F1} exceeds Body height {window.Body.ActualHeight:F1}.");
    }

    private static void AssertNewPresetReachable(MainWindow window, string context, bool requireNoScroll)
    {
        if (requireNoScroll)
            Assert.True(window.BrowsePanel.ScrollableHeight < 1, $"{context}: expected zero scroll, got {window.BrowsePanel.ScrollableHeight:F1}.");
        else
            window.BrowsePanel.ScrollToTop();
        window.UpdateLayout();

        var newPreset = TestDialog.Descendants(window.BrowsePanel).OfType<Button>()
            .Single(b => b.IsVisible && AutomationProperties.GetName(b) == "New preset");
        var bounds = newPreset.TransformToAncestor(window.BrowsePanel).TransformBounds(new Rect(newPreset.RenderSize));
        Assert.True(bounds.Top >= -1, $"{context}: New preset top {bounds.Top:F1} is clipped above BrowsePanel.");
        Assert.True(bounds.Bottom <= window.BrowsePanel.ViewportHeight + 1,
            $"{context}: New preset bottom {bounds.Bottom:F1} is clipped past BrowsePanel viewport {window.BrowsePanel.ViewportHeight:F1}.");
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

using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>Moving the curve by hand in the window, Lounge and the overlay, and the buttons that leave after a while.</summary>
[Collection(WpfCollection.Name)]
public class LiveEqTests(WpfThread wpf)
{
    private const int Khz1 = 5;

    private Task Run(Func<AppState, AutoEqController, string, Task> steps) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-live-");
        try
        {
            ThemeManager.SystemAnimationsEnabled = () => false;
            var state = new AppState { OnlineLookup = false, Genre = Genre.Rock, HasTrack = true, TrackTitle = "Song", Motion = MotionMode.Off };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName)
            {
                IgnoresRealCallsForTesting = true,
            };
            controller.PrepareReadyForTest(folder.FullName);
            await Applied(controller);
            await steps(state, controller, Path.Combine(folder.FullName, ApoConfig.PresetFileName));
        }
        finally
        {
            ThemeManager.ResetForTesting();
            folder.Delete(true);
        }
    });

    private static async Task Applied(AutoEqController controller)
    {
        await TestDialog.Until(() => !controller.IsApplyRetryPending && !controller.IsGlideActive, "pending APO apply");
        await TestDialog.Idle();
    }

    private static double Shipped(Genre genre, int band = Khz1) => DefaultPresets.For(genre).Gains[band];

    /// <summary>A point of the band's column, this many dB over the middle line.</summary>
    private static Point At(EqVisualizer curve, int band, double db)
    {
        if (!curve.Ribbon)
        {
            var plot = curve.PlotBounds;
            return new(plot.Left + plot.Width * (band + 0.5) / 10, plot.Top + plot.Height / 2 * (1 - db / 12));
        }
        var height = curve.ActualHeight - (curve.ActualHeight >= 90 ? 18 : 0);
        return new(curve.ActualWidth * (band + 0.5) / 10, height * (0.5 - db * 0.42 / 12));
    }

    private static void DragBy(EqVisualizer curve, int band, double db)
    {
        curve.Press(At(curve, band, 0));
        Assert.True(curve.IsDragging);
        curve.Drag(At(curve, band, db));
        curve.EndDrag();
    }

    // ---------- The sound ----------

    [Fact]
    public Task A_drag_is_heard_while_it_moves_and_not_only_when_it_stops() => Run(async (state, controller, file) =>
    {
        var heard = new HashSet<string>();
        for (var i = 1; i <= 40; i++)
        {
            Assert.True(controller.AdjustBand(Khz1, i * 0.1));
            await Task.Delay(10); // Always sooner than the next write.
            heard.Add(File.ReadAllText(file));
        }
        Assert.True(heard.Count >= 4, $"The file changed {heard.Count} times during the drag.");
        await Applied(controller);
        Assert.Contains($"1000 {ApoNumber(Shipped(Genre.Rock) + 4)}", File.ReadAllText(file));
        Assert.Equal(Shipped(Genre.Rock), state.Gains[Khz1]); // The preset is as it was.
    });

    private static string ApoNumber(double db) => db.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public Task It_stays_on_every_preset_with_Auto_on_until_Reset() => Run(async (state, controller, file) =>
    {
        Assert.False(state.CanReset);
        controller.AdjustBand(Khz1, 3);
        Assert.True(state.AutoMode);
        foreach (var genre in new[] { Genre.Jazz, Genre.Pop })
        {
            state.Genre = genre;
            Assert.Equal(Shipped(genre) + 3, state.SessionGains[Khz1], 6);
            Assert.True(state.CanReset);
        }
        Assert.Equal(SoundLayerKind.Adjustment, controller.Layers()[^1].Kind);

        // The editor and speech have their own sound.
        state.PreviewGains = new double[10];
        Assert.Equal(new double[10], state.SessionGains);
        Assert.False(state.CanAdjust);
        Assert.False(controller.AdjustBand(Khz1, 1));
        state.PreviewGains = null;
        state.AudioContext = new AudioContext(AudioContextKind.Spoken, "Podcast", "");
        Assert.Equal(VoiceMode.VoicePreset.Gains, state.SessionGains);
        Assert.False(state.ShowAdjustment);
        state.AudioContext = AudioContext.None;

        controller.ResetAdjustment();
        Assert.Equal(DefaultPresets.For(Genre.Pop).Gains, state.SessionGains);
        Assert.False(state.CanReset);
        await Applied(controller);
        Assert.Contains($"1000 {ApoNumber(Shipped(Genre.Pop))}", File.ReadAllText(file));
    });

    [Fact]
    public Task Reset_goes_to_the_original_sound_also_after_saving() => Run((state, controller, _) =>
    {
        controller.AdjustBand(Khz1, 3);
        Assert.Equal("Save to Rock", state.SaveAdjustmentText);
        controller.SaveAdjustment();
        Assert.Null(state.Adjustment);
        Assert.Equal(Shipped(Genre.Rock) + 3, state.Gains[Khz1], 6);
        Assert.Equal(("Saved to Rock", "Saved"), (state.AdjustmentText, state.AdjustmentLabel));
        Assert.True(state is { AutoMode: true, CanReset: true, CanSaveAdjustment: false, CanUndoAdjustment: true });

        controller.AdjustBand(0, 1); // On top of what was saved.
        controller.ResetAdjustment();
        Assert.Equal(DefaultPresets.For(Genre.Rock).Gains, state.SessionGains);
        Assert.False(state.GenrePresets.IsEdited(Genre.Rock));
        Assert.Equal("Rock is back to its default", state.AdjustmentText);

        controller.Undo(); // Both come back.
        Assert.Equal(Shipped(Genre.Rock) + 3, state.Gains[Khz1], 6);
        Assert.Equal(1, state.Adjustment!.Changes[0]);
        Assert.False(state.CanUndo);

        // Only the genre that plays.
        state.Genre = Genre.Jazz;
        controller.ResetAdjustment();
        Assert.True(state.GenrePresets.IsEdited(Genre.Rock));
        state.Genre = Genre.Rock;
        Assert.Equal("Rock has your saved changes", state.AdjustmentText);
        Assert.False(state.CanUndo); // That was about Jazz.

        // One band goes to the original sound too, not to what was saved.
        controller.ResetBand(Khz1);
        Assert.Equal(Shipped(Genre.Rock), state.SessionGains[Khz1], 6);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Saving_can_be_undone() => Run((state, controller, _) =>
    {
        controller.AdjustBand(Khz1, 3);
        controller.SaveAdjustment();
        controller.Undo();
        Assert.False(state.GenrePresets.IsEdited(Genre.Rock));
        Assert.Equal(3, state.Adjustment!.Changes[Khz1]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_personal_preset_goes_back_to_how_it_was_saved_and_Default_to_flat() => Run((state, controller, _) =>
    {
        var mine = new double[10];
        mine[2] = 4;
        Assert.Null(controller.SaveCustom(null, "Mine", mine));
        controller.AdjustBand(2, 2);
        controller.ResetAdjustment();
        Assert.Equal(mine, state.SessionGains);
        Assert.Equal("Mine is back to how you saved it", state.AdjustmentText);
        controller.Undo();
        controller.SaveAdjustment();
        Assert.Equal(("Mine", 6.0), (state.ActiveCustom!.Name, state.ActiveCustom.Gains[2]));
        Assert.False(state.CanReset);
        controller.Undo();
        Assert.Equal(4, state.ActiveCustom!.Gains[2]);

        // Auto uses Default when there's no genre, and changing it doesn't turn Auto off.
        state.AutoMode = true;
        state.ActiveCustom = state.Customs.First(p => p.IsDefault);
        controller.AdjustBand(0, 2);
        controller.SaveAdjustment();
        Assert.Equal(2, state.ActiveCustom.Gains[0]);
        Assert.True(state is { AutoMode: true, CanReset: true });
        controller.ResetAdjustment();
        Assert.Equal(new double[10], state.ActiveCustom.Gains);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Moving_the_curve_turns_the_equalizer_on_again() => Run(async (state, controller, file) =>
    {
        Assert.True(controller.SetBypass(true));
        controller.AdjustBand(Khz1, 3);
        Assert.False(state.Bypassed);
        await Applied(controller);
        Assert.Contains($"1000 {ApoNumber(Shipped(Genre.Rock) + 3)}", File.ReadAllText(file));
    });

    [Fact]
    public void It_survives_a_restart()
    {
        var folder = Directory.CreateTempSubdirectory("ae-live-settings-");
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            new Settings { Adjustment = [0, 0, 0, 0, 0, 2.5, 0, 0, 0, 0] }.Save(path);
            Assert.Equal(2.5, EqAdjustment.Of(Settings.Load(path).Adjustment)!.Changes[Khz1]);
        }
        finally { folder.Delete(true); }
    }

    // ---------- The views ----------

    private Task RunWindow(Func<AppState, AutoEqController, MainWindow, Task> steps) => Run(async (state, controller, _) =>
    {
        var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false };
        try
        {
            window.Show();
            state.ApoState = ApoState.Ready;
            await Applied(controller);
            await steps(state, controller, window);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Every_view_moves_the_same_curve() => RunWindow(async (state, controller, window) =>
    {
        var studio = window.MainEq;
        Assert.True(studio.CanMove);
        var line = window.StatusLine.ActualHeight;
        var height = studio.ActualHeight;

        // Grabbing away from the curve doesn't make it jump, and a click changes nothing.
        studio.Press(At(studio, Khz1, -6));
        studio.Drag(At(studio, Khz1, -6) + new Vector(0, 1));
        studio.EndDrag();
        Assert.Null(state.Adjustment);

        DragBy(studio, Khz1, 3);
        await TestDialog.Idle();
        Assert.Equal(3, state.Adjustment!.Changes[Khz1]);
        Assert.True(window.ResetAdjustmentButton.IsVisible && window.SaveAdjustmentButton.IsVisible);
        Assert.Equal(line, window.StatusLine.ActualHeight, 1); // The buttons don't resize the curve under the drag.
        Assert.Equal(height, studio.ActualHeight, 1);

        state.LoungeMode = true;
        await TestDialog.Idle();
        var lounge = window.LoungePanel;
        var hero = lounge.HeroGrid.TranslatePoint(default, lounge);
        Assert.Equal(Shipped(Genre.Rock) + 3, lounge.LoungeEq.Gains![Khz1], 6);
        DragBy(lounge.LoungeEq, Khz1, -1);
        Assert.Equal(2, state.Adjustment.Changes[Khz1]);
        Assert.True(lounge.LoungeResetButton.IsVisible && lounge.LoungeSaveButton.IsVisible);

        var overlay = new OverlayWindow(state, controller.SetBypass, controller) { ShowInTaskbar = false };
        try
        {
            overlay.Show();
            await TestDialog.Idle();
            overlay.Activity(pressed: true);
            DragBy(overlay.OverlayEq, 0, 2);
            Assert.Equal((2, 2), (state.Adjustment.Changes[0], state.Adjustment.Changes[Khz1]));
            Assert.Equal("Adjusted", overlay.AdjustmentLine.Text);

            TestDialog.Invoke(overlay.OverlayResetButton);
            await TestDialog.Idle();
            Assert.Null(state.Adjustment);
            Assert.True(overlay.OverlayUndoButton.IsVisible);
            Assert.False(overlay.OverlayResetButton.IsVisible);
        }
        finally { overlay.Close(); }

        // Without anything to say, the room stays so the song doesn't move.
        controller.ClearUndo();
        await TestDialog.Idle();
        Assert.False(lounge.LoungeResetButton.IsVisible);
        Assert.Equal(hero, lounge.HeroGrid.TranslatePoint(default, lounge));
    });

    [Fact]
    public Task A_double_click_puts_the_band_back_and_it_stays_in_range() => RunWindow((state, _, window) =>
    {
        var curve = window.MainEq;
        DragBy(curve, Khz1, 40);
        Assert.Equal(EqPreset.MaxGain, state.AdjustedGains![Khz1]);
        DragBy(curve, Khz1, -2); // From the top, not from where the pointer got to.
        Assert.Equal(EqPreset.MaxGain - 2, state.AdjustedGains![Khz1]);
        curve.Press(At(curve, Khz1, 0), clicks: 2);
        Assert.Null(state.Adjustment);
        Assert.False(curve.IsDragging);

        // A new song in the middle of a drag.
        curve.Press(At(curve, Khz1, 0));
        curve.Drag(At(curve, Khz1, 2));
        state.Genre = Genre.Jazz;
        Assert.False(curve.IsDragging);
        Assert.Equal(Shipped(Genre.Jazz) + 2, state.AdjustedGains![Khz1], 6);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_keyboard_moves_it_too() => RunWindow((state, _, window) =>
    {
        var curve = window.MainEq;
        void Key(Key key) => curve.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
            { RoutedEvent = UIElement.KeyDownEvent });
        curve.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, curve) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
        for (var i = 0; i < 9; i++) Key(System.Windows.Input.Key.Left); // The pointer may be over another band.
        Key(System.Windows.Input.Key.Right);
        Key(System.Windows.Input.Key.Up);
        Key(System.Windows.Input.Key.Up);
        Assert.Equal(1, state.Adjustment!.Changes[1]);
        Key(System.Windows.Input.Key.Delete);
        Assert.Null(state.Adjustment);
        return Task.CompletedTask;
    });

    // ---------- Hiding the buttons ----------

    [Fact]
    public Task In_Lounge_everything_leaves_and_comes_back_at_once() => RunWindow(async (state, controller, window) =>
    {
        state.LoungeMode = true;
        controller.AdjustBand(Khz1, 3);
        await TestDialog.Idle();
        var lounge = window.LoungePanel;
        double[] Shown() => [lounge.TopChrome.Opacity, lounge.ActionChrome.Opacity, lounge.AdjustChrome.Opacity, lounge.LoungeEq.HandleOpacity];

        lounge.LoungeEq.Press(At(lounge.LoungeEq, Khz1, 0));
        Assert.False(lounge.IsIdleTimerRunning); // Holding a band still isn't leaving it.
        lounge.EnterIdleForTesting();
        Assert.Equal([1, 1, 1, 1], Shown());
        lounge.LoungeEq.EndDrag();
        Assert.True(lounge.IsIdleTimerRunning);

        lounge.EnterIdleForTesting();
        Assert.Equal([0, 0, 0, 0], Shown());
        Assert.False(lounge.AdjustChrome.IsHitTestVisible);
        lounge.WakeChromeForTesting();
        Assert.Equal([1, 1, 1, 1], Shown());
    });

    [Fact]
    public Task The_overlay_waits_as_long_as_Lounge_and_grows_only_while_its_used() => RunWindow(async (state, controller, window) =>
    {
        var overlay = new OverlayWindow(state, controller.SetBypass, controller) { ShowInTaskbar = false };
        try
        {
            overlay.PlaceAt(20, 20);
            overlay.Show();
            await TestDialog.Idle();
            Assert.Equal(window.LoungePanel.IdleTimeout, overlay.Chrome.Timeout);
            Assert.True(overlay.Chrome.IsWaiting);
            Assert.Equal((156, false), (overlay.Height, overlay.IsGrown));

            overlay.Activity(pressed: false);
            Assert.Equal((266, 20), (overlay.Height, overlay.Top));
            overlay.Chrome.Hide();
            Assert.Equal((0, 0, 0), (overlay.TopButtons.Opacity, overlay.BottomButtons.Opacity, overlay.OverlayEq.HandleOpacity));
            Assert.False(overlay.BottomButtons.IsHitTestVisible);
            Assert.Equal(156, overlay.Height);

            overlay.Activity(pressed: false);
            Assert.Equal((1, 1, 266), (overlay.TopButtons.Opacity, overlay.BottomButtons.Opacity, overlay.Height));

            // At the bottom of the screen it grows upwards, and the saved place is the one at rest.
            overlay.Chrome.Hide();
            var bottom = SystemParameters.WorkArea.Bottom - 156;
            overlay.Top = bottom;
            overlay.Activity(pressed: false);
            Assert.Equal(bottom - 110, overlay.Top, 1);
            Assert.Equal(bottom, overlay.RestTop, 1);
            overlay.Chrome.Hide();
            Assert.Equal(bottom, overlay.Top, 1);

            // During a call there's nothing to move, and the buttons stay.
            state.AudioContext = new AudioContext(AudioContextKind.Call, "Call", "");
            await TestDialog.Idle();
            Assert.False(overlay.Chrome.IsIdle);
            overlay.Activity(pressed: false);
            Assert.False(overlay.IsGrown);
            overlay.Chrome.Hide();
            Assert.Equal(1, overlay.BottomButtons.Opacity);
        }
        finally { overlay.Close(); }
    });
}

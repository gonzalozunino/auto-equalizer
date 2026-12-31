using System.IO;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;
using AutoEqualizer.Why;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class GlideBypassVoiceTests(WpfThread wpf)
{
    private sealed class FakeVoice : VoiceInput
    {
        public Action<float[]>? Hear;
        public Action? Fail;
        public string Text = "Dinner with friends";
        public int OpenCount;
        public volatile bool IsOpen;
        public ManualResetEventSlim Opened { get; } = new(false);
        public ManualResetEventSlim TranscribeEntered { get; } = new(false);
        public ManualResetEventSlim AllowTranscribe { get; } = new(true);

        public override void Prepare() { }

        public override IDisposable Open(Action<float[]> heard, Action failed)
        {
            Interlocked.Increment(ref OpenCount);
            Hear = heard;
            Fail = failed;
            IsOpen = true;
            Opened.Set();
            return new Closing(() => IsOpen = false);
        }

        public override string Transcribe(float[] samples, CancellationToken ct)
        {
            TranscribeEntered.Set();
            AllowTranscribe.Wait(ct);
            return Text;
        }

        public void Say(string text, bool pause = false)
        {
            Text = text;
            Hear!(new float[8000]);
            Hear([.. Enumerable.Range(0, 16000).Select(i => (float)Math.Sin(i * 0.4) * 0.3f)]);
            if (pause) Hear(new float[24000]);
        }

        private sealed class Closing(Action close) : IDisposable
        {
            public void Dispose() => close();
        }
    }

    private Task Run(Func<AppState, AutoEqController, string, Task> steps) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-glide-");
        var apoDir = Directory.CreateTempSubdirectory("ae-apo-");
        try
        {
            var state = new AppState { Genre = Genre.Rock, SmoothTransitions = true, PauseForCalls = true };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName)
            {
                IgnoresRealCallsForTesting = true,
            };
            controller.PrepareReadyForTest(apoDir.FullName);
            await steps(state, controller, Path.Combine(apoDir.FullName, ApoConfig.PresetFileName));
        }
        finally
        {
            folder.Delete(true);
            apoDir.Delete(true);
        }
    });

    [Fact]
    public Task Transient_APO_write_failure_during_Rock_to_Metal_glide_retries_until_applied() => Run((state, controller, presetPath) =>
    {
        var clock = TimeSpan.Zero;
        controller.GlideNow = () => clock;

        // Initial snap to Rock.
        controller.ApplyNowForTest(instant: true);
        Assert.Contains("62 4.0", File.ReadAllText(presetPath));

        // Switch to Metal with smooth transitions enabled.
        state.Genre = Genre.Metal;
        controller.ApplyNowForTest();
        Assert.True(controller.IsGlideActive);

        // Steps 45..270 ms succeed.
        for (var ms = 45; ms <= 270; ms += 45)
        {
            clock = TimeSpan.FromMilliseconds(ms);
            controller.StepGlideForTest();
        }

        // At 315 ms (where Rock -> Metal reaches quantized target), fail the APO write once.
        var allowWrites = false;
        controller.Apo.WriteFilter = () => allowWrites;
        clock = TimeSpan.FromMilliseconds(315);
        controller.StepGlideForTest();
        Assert.True(controller.HasUnappliedGlideTarget);
        // The 62 Hz band rounds to 5.0 before the other bands have arrived.
        var target = ApoConfig.RenderPreset(DefaultPresets.For(Genre.Metal), "Metal");
        Assert.NotEqual(target, File.ReadAllText(presetPath));

        // Next tick (360 ms) succeeds and commits the exact Metal target!
        allowWrites = true;
        clock = TimeSpan.FromMilliseconds(360);
        controller.StepGlideForTest();
        Assert.False(controller.HasUnappliedGlideTarget);
        Assert.Equal(target, File.ReadAllText(presetPath));
        Assert.DoesNotContain("Couldn't update Equalizer APO", state.Status);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Persistent_APO_write_failure_during_glide_never_reports_early_success_and_shows_error_after_retries() => Run((state, controller, presetPath) =>
    {
        var clock = TimeSpan.Zero;
        controller.GlideNow = () => clock;
        var dinner = new SoundSession("Dinner with friends", SoundAssistant.Suggest("Dinner with friends")!, 1);

        // Initial snap to Rock.
        controller.ApplyNowForTest(instant: true);
        Assert.Null(state.AppliedGains);

        // Start a session + switch to Metal so AppliedGains would change on successful apply.
        controller.StartSession(dinner);
        state.Genre = Genre.Metal;
        controller.ApplyNowForTest();
        Assert.Null(state.AppliedGains); // Must NOT report AppliedGains before commit!

        // Fail every APO write through completion and all 5 retries.
        controller.Apo.WriteFilter = () => false;
        for (var ms = 45; ms <= 450; ms += 45)
        {
            clock = TimeSpan.FromMilliseconds(ms);
            controller.StepGlideForTest();
        }

        Assert.False(controller.IsGlideActive);
        Assert.True(controller.HasUnappliedGlideTarget);
        Assert.True(controller.IsApplyRetryPending);
        Assert.Null(state.AppliedGains);

        // Run the remaining 4 retries (5 total failures -> error shown).
        for (var i = 0; i < 4; i++) controller.ApplyNowForTest();
        Assert.StartsWith("Couldn't update Equalizer APO:", state.Status);
        Assert.False(controller.IsApplyRetryPending);
        Assert.Null(state.AppliedGains);

        // Once writes recover, retry succeeds, clears the error, and updates AppliedGains.
        controller.Apo.WriteFilter = null;
        controller.ApplyNowForTest();
        Assert.False(controller.HasUnappliedGlideTarget);
        Assert.Equal("Equalizer APO updated.", state.Status);
        Assert.NotNull(state.AppliedGains);
        Assert.Contains("Preset: Metal.", File.ReadAllText(presetPath));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Exit_90ms_into_Rock_to_Metal_glide_with_all_effects_off_flushes_exact_Metal_target() => wpf.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-exit-");
        var apoDir = Directory.CreateTempSubdirectory("ae-exit-apo-");
        var presetPath = Path.Combine(apoDir.FullName, ApoConfig.PresetFileName);
        try
        {
            var clock = TimeSpan.Zero;
            var state = new AppState { Genre = Genre.Rock, SmoothTransitions = true };
            using (var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName))
            {
                controller.GlideNow = () => clock;
                controller.PrepareReadyForTest(apoDir.FullName);

                // Initial snap to Rock.
                controller.ApplyNowForTest(instant: true);
                Assert.Contains("62 4.0", File.ReadAllText(presetPath));

                // Start gliding to Metal and advance only 90 ms (intermediate 4.5 dB at 62 Hz).
                state.Genre = Genre.Metal;
                controller.ApplyNowForTest();
                clock = TimeSpan.FromMilliseconds(90);
                controller.StepGlideForTest();
                Assert.Contains("62 4.5", File.ReadAllText(presetPath));
                Assert.True(controller.IsGlideActive);
            }

            // Dispose MUST have flushed the exact plain Metal target (5.0 dB at 62 Hz)!
            var finalText = File.ReadAllText(presetPath);
            Assert.Contains("Preset: Metal.", finalText);
            Assert.Contains("62 5.0", finalText);
            return Task.CompletedTask;
        }
        finally
        {
            folder.Delete(true);
            apoDir.Delete(true);
        }
    });

    [Fact]
    public Task Bypass_is_rejected_during_comparison_and_never_flips_state() => Run((state, controller, presetPath) =>
    {
        var rock = DefaultPresets.For(Genre.Rock).Gains.ToArray();
        var metal = DefaultPresets.For(Genre.Metal).Gains.ToArray();

        Assert.True(controller.CompareSuggestion(rock, metal, after: true));
        Assert.True(controller.IsBusyForBypass);
        Assert.False(controller.ToggleBypass());
        Assert.False(controller.SetBypass(true));
        Assert.False(state.Bypassed);
        Assert.Contains("Preset: Sound assistant.", File.ReadAllText(presetPath));

        controller.EndSuggestion();
        Assert.False(controller.IsBusyForBypass);
        Assert.True(controller.ToggleBypass());
        Assert.True(state.Bypassed);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Outstanding_glide_cannot_overwrite_an_active_bypass() => Run((state, controller, presetPath) =>
    {
        var clock = TimeSpan.Zero;
        controller.GlideNow = () => clock;

        controller.ApplyNowForTest(instant: true);
        state.Genre = Genre.Metal;
        controller.ApplyNowForTest();
        Assert.True(controller.IsGlideActive);

        // Engage bypass while glide is active.
        Assert.True(controller.SetBypass(true));
        Assert.Contains("A/B original (level-matched)", File.ReadAllText(presetPath));

        // Even if a queued glide tick fires, bypass MUST remain intact.
        clock = TimeSpan.FromMilliseconds(450);
        controller.StepGlideForTest();
        Assert.Contains("A/B original (level-matched)", File.ReadAllText(presetPath));
        Assert.DoesNotContain("62 5.0", File.ReadAllText(presetPath));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Level_matched_AB_matches_loudness_while_True_Bypass_writes_zero_dB_preamp() => Run((state, controller, presetPath) =>
    {
        // Default: level-matched A/B (TrueBypass = false).
        Assert.False(state.TrueBypass);
        Assert.False(new Settings().TrueBypass);
        Assert.False(new Settings().SmoothTransitions);
        Assert.False(new Settings().BypassHotkey);
        Assert.False(state.BypassHotkey);
        Assert.False(new Settings().VoiceHotkey);

        controller.ApplyNowForTest(instant: true);
        Assert.True(controller.SetBypass(true));

        var levelMatched = File.ReadAllText(presetPath);
        Assert.Contains("Preset: A/B original (level-matched).", levelMatched);
        Assert.Contains("Preamp: -5.0 dB", levelMatched);
        Assert.Equal("Original sound (level-matched A/B)", WhyRow.From(controller.Layers(), state, controller.PresetReason, controller.Volume)[0].Name);

        // Switch to diagnostic True 0 dB bypass.
        state.TrueBypass = true;
        var trueBypass = File.ReadAllText(presetPath);
        Assert.Contains("Preset: Bypass (0 dB).", trueBypass);
        Assert.Contains("Preamp: 0.0 dB", trueBypass);
        Assert.Equal("True bypass (0 dB)", WhyRow.From(controller.Layers(), state, controller.PresetReason, controller.Volume)[0].Name);
        return Task.CompletedTask;
    });

    [Fact]
    public Task QuickVoice_second_shortcut_stops_early_without_double_mic() => Run(async (state, controller, _) =>
    {
        var voice = new FakeVoice();
        using var quick = new QuickVoiceController(state, controller, voice, showToasts: false);

        quick.Toggle();
        await TestDialog.Until(() => voice.Opened.IsSet, "mic to open");
        Assert.Equal(1, voice.OpenCount);
        Assert.True(state.QuickVoiceListening);

        // Speak without trailing silence, then press shortcut a second time to stop early.
        voice.Say("Dinner with friends", pause: false);
        quick.Toggle();

        await TestDialog.Until(() => state.HasSession, "session to start");
        Assert.Equal(1, voice.OpenCount);
        Assert.False(voice.IsOpen);
        Assert.False(state.QuickVoiceListening);
        Assert.Equal("Dinner with friends", state.Session?.Phrase);
    });

    [Fact]
    public Task QuickVoice_uses_the_usual_intensity_and_teaches_nothing() => Run(async (state, controller, _) =>
    {
        var usual = controller.Usual;
        Assert.True(usual.SetEnabled(true));
        for (var i = 0; i < 3; i++) Assert.True(usual.Used(usual.Output, SoundAssistant.Suggest("more bass")!, controller.GenreInUse, 60));
        Assert.Equal(3, usual.Usual.Single().Choices);
        var voice = new FakeVoice();
        using var quick = new QuickVoiceController(state, controller, voice, showToasts: false);
        quick.Toggle();
        await TestDialog.Until(() => voice.Opened.IsSet, "mic to open");
        voice.Say("More bass", pause: false);
        quick.Toggle();
        await TestDialog.Until(() => state.HasSession, "session to start");
        Assert.Equal(0.6, state.Session?.Intensity);
        Assert.Equal(3, usual.Usual.Single().Choices);
    });

    [Fact]
    public Task QuickVoice_disable_while_active_cancels_cleanly_without_starting_session() => Run(async (state, controller, _) =>
    {
        var voice = new FakeVoice();
        voice.AllowTranscribe.Reset();
        using var quick = new QuickVoiceController(state, controller, voice, showToasts: false);

        quick.Toggle();
        await TestDialog.Until(() => voice.Opened.IsSet, "mic to open");
        voice.Say("Dinner with friends", pause: true);
        await TestDialog.Until(() => voice.TranscribeEntered.IsSet, "transcription to start");

        // Disable while transcribing.
        quick.SetEnabled(false);
        await TestDialog.Until(() => !quick.IsActive, "canceled voice turn to release ownership");
        Assert.False(state.QuickVoiceListening);
        Assert.False(voice.IsOpen);
        Assert.False(quick.IsActive);

        // Unblock transcription; canceled/disabled turn must NOT start a session.
        voice.AllowTranscribe.Set();
        await Task.Delay(100);
        await TestDialog.Idle();
        Assert.False(state.HasSession);
    });

    [Fact]
    public Task QuickVoice_discards_stale_result_after_output_change() => Run(async (state, controller, _) =>
    {
        var voice = new FakeVoice();
        voice.AllowTranscribe.Reset();
        using var quick = new QuickVoiceController(state, controller, voice, showToasts: true);

        quick.Toggle();
        await TestDialog.Until(() => voice.Opened.IsSet, "mic to open");
        voice.Say("Dinner with friends", pause: true);
        await TestDialog.Until(() => voice.TranscribeEntered.IsSet, "transcription to start");

        Assert.True(quick.ToastVisible);
        // Audio output changes while transcribing.
        state.Output = new OutputDevice(Guid.NewGuid(), "Different Speakers", OutputStatus.Registered);
        voice.AllowTranscribe.Set();

        await TestDialog.Until(() => !quick.IsActive, "quick voice to finish");
        await TestDialog.Idle();
        Assert.False(state.HasSession);
        Assert.False(quick.ToastVisible);
    });

    [Fact]
    public Task Quick_voice_waits_for_modal_assistant_and_microphone_cleanup() => Run(async (state, controller, _) =>
    {
        var voice = new FakeVoice();
        using var quick = new QuickVoiceController(state, controller, voice, showToasts: true);
        controller.AssistantOpen = true;
        quick.Toggle();
        Assert.False(quick.IsActive);
        controller.AssistantOpen = false;
        quick.Toggle();
        await TestDialog.Until(() => voice.Opened.IsSet, "first microphone");
        quick.SetEnabled(false);
        quick.SetEnabled(true);
        quick.Toggle();
        await TestDialog.Until(() => !quick.IsActive, "microphone cleanup");
        Assert.Equal(1, voice.OpenCount);
        Assert.False(voice.IsOpen);
        Assert.False(controller.QuickVoiceActive);
        Assert.False(state.HasSession);
        Assert.False(quick.ToastVisible);
    });

    [Fact]
    public Task Disabling_idle_quick_voice_preserves_modal_listening() => Run((state, controller, path) =>
    {
        using var quick = new QuickVoiceController(state, controller, new FakeVoice(), showToasts: true);
        controller.SetListening(true);
        var quiet = File.ReadAllText(path);
        quick.SetEnabled(false);
        Assert.True(controller.IsBusyForQuickVoice);
        Assert.Equal(quiet, File.ReadAllText(path));
        controller.SetListening(false);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Failed_bypass_does_not_confirm_or_schedule_a_late_switch() => Run((state, controller, path) =>
    {
        controller.ApplyNowForTest(instant: true);
        var before = File.ReadAllText(path);
        controller.Apo.WriteFilter = () => false;
        Assert.False(controller.ToggleBypass());
        Assert.False(state.Bypassed);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.False(controller.IsApplyRetryPending);
        controller.Apo.WriteFilter = null;
        Assert.True(controller.ToggleBypass());
        controller.Apo.WriteFilter = () => false;
        Assert.False(controller.ToggleBypass());
        Assert.True(state.Bypassed);
        controller.Apo.WriteFilter = null;
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Explicit_edits_and_sessions_take_over_bypass(bool edit) => Run((state, controller, path) =>
    {
        Assert.True(controller.SetBypass(true));
        if (edit) state.PreviewGains = DefaultPresets.For(Genre.Metal).Gains;
        else controller.StartSession(new SoundSession("Dinner", SoundAssistant.Suggest("Dinner with friends")!, 1));
        controller.ApplyNowForTest(true);
        Assert.False(state.Bypassed);
        Assert.DoesNotContain("A/B original", File.ReadAllText(path));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Switching_outputs_drops_previous_correction_immediately() => Run((state, controller, path) =>
    {
        controller.RunCalibration(session => Assert.True(session.Save(new SoundProfile(1, [2,2,0,0,0,0,0,0,0,0]), 1)));
        Assert.Contains("62 6.0", File.ReadAllText(path));
        controller.PrepareReadyForTest(Path.GetDirectoryName(path)!, new OutputDevice(Guid.NewGuid(), "Speakers", OutputStatus.Registered));
        Assert.False(controller.IsGlideActive);
        Assert.Contains("62 4.0", File.ReadAllText(path));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Closing_comparison_clears_bypass_message() => Run((state, controller, path) =>
    {
        Assert.True(controller.SetBypass(true));
        var basis = controller.SessionBasis();
        Assert.True(controller.CompareSuggestion(basis, basis, true));
        controller.EndSuggestion();
        Assert.False(state.Bypassed);
        Assert.DoesNotContain("Bypassed", state.Status);
        return Task.CompletedTask;
    });

    private static readonly AudioContext Call = new(AudioContextKind.Call, "Call", "Microsoft Teams is using your microphone");

    private static void StartCall(AutoEqController controller)
    {
        controller.UpdateCallContext(Call, TimeSpan.Zero);
        controller.UpdateCallContext(Call, TimeSpan.FromSeconds(4));
    }

    private static void EndCall(AutoEqController controller)
    {
        controller.UpdateCallContext(null, TimeSpan.FromSeconds(10));
        controller.UpdateCallContext(null, TimeSpan.FromSeconds(14));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Call_takes_over_AB_and_returns_to_what_was_playing(bool bypassed) => Run((state, controller, path) =>
    {
        controller.ApplyNowForTest(instant: true);
        if (bypassed) Assert.True(controller.SetBypass(true));
        var before = File.ReadAllText(path);

        StartCall(controller);
        Assert.True(state.InCall);
        Assert.False(state.HearingBypass);
        Assert.False(state.CanBypass);
        Assert.False(controller.ToggleBypass());
        // Smooth transitions are on in these tests: a call must not wait for a glide.
        Assert.False(controller.IsGlideActive);
        Assert.Contains("Preset: Call bypass.", File.ReadAllText(path));
        Assert.Contains("Preamp: -5.0 dB", File.ReadAllText(path));
        Assert.StartsWith("Paused for your call", state.Status);
        Assert.Equal(Call.Reason, Assert.Single(WhyRow.From(controller.Layers(), state, controller.PresetReason, 1)).Why);

        // Changing the kind of A/B must not leak into the call.
        state.TrueBypass = true;
        Assert.Contains("Preset: Call bypass.", File.ReadAllText(path));
        Assert.StartsWith("Paused for your call", state.Status);
        state.TrueBypass = false;

        EndCall(controller);
        Assert.False(state.InCall);
        Assert.Equal(bypassed, state.Bypassed);
        Assert.Equal(bypassed, state.HearingBypass);
        Assert.False(controller.IsGlideActive);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal(bypassed, state.Status.StartsWith("Bypassed", StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Resume_EQ_during_a_call_turns_AB_off() => Run((state, controller, path) =>
    {
        Assert.True(controller.SetBypass(true));
        StartCall(controller);
        controller.OverrideCall();
        Assert.False(state.InCall);
        Assert.False(state.Bypassed);
        Assert.True(state.CanBypass);
        Assert.Contains("Preset: Rock.", File.ReadAllText(path));
        Assert.Equal("Equalizer resumed for this call.", state.Status);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Quick_voice_does_not_open_the_microphone_during_a_call() => Run((state, controller, _) =>
    {
        var voice = new FakeVoice();
        using var quick = new QuickVoiceController(state, controller, voice);
        StartCall(controller);
        quick.Toggle();
        Assert.True(quick.ToastVisible); // Says why nothing happened.
        Assert.False(quick.IsActive);
        Assert.Equal(0, voice.OpenCount);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AB_button_explains_why_it_is_unavailable() => Run(async (state, controller, _) =>
    {
        var window = new MainWindow(state, controller) { AllowClose = true, ShowInTaskbar = false };
        try
        {
            window.Show();
            await TestDialog.Idle();
            Assert.True(window.BypassButton.IsEnabled);
            Assert.Equal("EQ", window.BypassActiveState);
            state.PreviewGains = new double[10];
            Assert.False(window.BypassButton.IsEnabled);
            Assert.Equal("Finish editing the preset to compare", window.BypassButton.ToolTip);
            state.PreviewGains = null;
            Assert.True(window.BypassButton.IsEnabled);
            Assert.True(controller.SetBypass(true));
            Assert.Equal("Original", window.BypassActiveState);
            StartCall(controller);
            Assert.False(window.BypassButton.IsEnabled);
            Assert.Equal("EQ", window.BypassActiveState);
            Assert.Equal(System.Windows.Visibility.Visible, window.BypassCallOutline.Visibility);
            EndCall(controller);
            Assert.True(window.BypassButton.IsEnabled);
            Assert.Equal("Original", window.BypassActiveState);
            Assert.Equal(System.Windows.Visibility.Collapsed, window.BypassCallOutline.Visibility);
        }
        finally { window.Close(); }
    });
}

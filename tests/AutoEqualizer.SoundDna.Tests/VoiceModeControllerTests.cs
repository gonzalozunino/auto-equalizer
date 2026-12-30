using System.IO;
using System.Windows.Threading;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna.Tests;

[Collection(WpfCollection.Name)]
public class VoiceModeControllerTests(WpfThread wpf)
{
    private static readonly AudioContext TeamsCall =
        new(AudioContextKind.Call, "Call", "Microsoft Teams is using your microphone");

    private static SoundSession Dinner =>
        new("Dinner with friends", SoundAssistant.Suggest("Dinner with friends")!, 1);

    private Task Run(Func<AppState, AutoEqController, string, Task> steps) => wpf.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("ae-voice-ctrl-");
        try
        {
            var state = new AppState
            {
                ApoState = ApoState.Ready,
                Genre = Genre.Rock,
                OnlineLookup = false,
                PauseForCalls = true,
                VoiceModeForPodcasts = true,
            };
            using var controller = new AutoEqController(state, Dispatcher.CurrentDispatcher, new Settings(), folder.FullName);
            controller.Apo.UseConfigDirForTesting(folder.FullName);
            controller.WatchingOutputForTesting = true;
            controller.SelectOutputForTesting(new OutputDevice(Guid.NewGuid(), "Headphones", OutputStatus.Registered));
            await steps(state, controller, folder.FullName);
        }
        finally { folder.Delete(true); }
    });

    private static string ReadPresetFile(string folder) =>
        File.ReadAllText(Path.Combine(folder, ApoConfig.PresetFileName));

    [Fact]
    public void Settings_And_AppState_Default_To_OptIn()
    {
        var settings = new Settings();
        Assert.False(settings.PauseForCalls);
        Assert.False(settings.VoiceModeForPodcasts);

        var state = new AppState();
        Assert.False(state.PauseForCalls);
        Assert.False(state.VoiceModeForPodcasts);
    }

    [Fact]
    public Task Call_blocks_comparison_and_takes_over_active_comparison_then_restores() => Run((state, controller, folder) =>
    {
        var basis = controller.SessionBasis();
        var suggested = Dinner.Apply(basis);

        // Start a comparison before any call.
        Assert.True(controller.CanCalibrate);
        Assert.True(controller.CompareSuggestion(basis, suggested, after: true));
        Assert.Contains("Preset: Sound assistant.", ReadPresetFile(folder));

        // Call arrives and sustains for 4s -> immediately takes ownership of APO from comparison.
        controller.UpdateCallContext(TeamsCall, TimeSpan.FromSeconds(0));
        Assert.False(state.InCall);
        controller.UpdateCallContext(TeamsCall, TimeSpan.FromSeconds(4));
        Assert.True(state.InCall);
        Assert.False(controller.CanCalibrate);
        Assert.False(controller.CompareSuggestion(basis, suggested, after: false));
        Assert.Contains("Preset: Call bypass.", ReadPresetFile(folder));
        Assert.Contains("Preamp: -5.0 dB", ReadPresetFile(folder));

        // Call ends after exit grace -> restores active music EQ cleanly.
        controller.UpdateCallContext(null, TimeSpan.FromSeconds(10));
        Assert.True(state.InCall);
        controller.UpdateCallContext(null, TimeSpan.FromSeconds(14));
        Assert.False(state.InCall);
        Assert.True(controller.CanCalibrate);
        Assert.Contains("Preset: Rock.", ReadPresetFile(folder));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Listening_attenuation_is_preserved_during_call_bypass() => Run((state, controller, folder) =>
    {
        controller.UpdateCallContext(TeamsCall, TimeSpan.FromSeconds(0));
        controller.UpdateCallContext(TeamsCall, TimeSpan.FromSeconds(4));
        Assert.True(state.InCall);
        Assert.Contains("Preset: Call bypass.", ReadPresetFile(folder));
        Assert.Contains("Preamp: -5.0 dB", ReadPresetFile(folder));

        controller.SetListening(true);
        var attenuated = ReadPresetFile(folder);
        Assert.Contains("Preset: Call bypass.", attenuated);
        Assert.Contains("Preamp: -25.0 dB", attenuated);

        controller.SetListening(false);
        var restored = ReadPresetFile(folder);
        Assert.Contains("Preset: Call bypass.", restored);
        Assert.Contains("Preamp: -5.0 dB", restored);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Device_swap_and_active_session_are_preserved_across_call() => Run((state, controller, folder) =>
    {
        controller.StartSession(Dinner);
        Assert.True(state.HasSession);

        // Enter call.
        controller.UpdateCallContext(TeamsCall, TimeSpan.FromSeconds(0));
        controller.UpdateCallContext(TeamsCall, TimeSpan.FromSeconds(4));
        Assert.True(state.InCall);
        Assert.Contains("Preset: Call bypass.", ReadPresetFile(folder));

        // Swap output device mid-call -> bypass stays active in APO and session stays intact.
        var speakers = new OutputDevice(Guid.NewGuid(), "Desk Speakers", OutputStatus.Registered);
        controller.SelectOutputForTesting(speakers, resetVolume: true);
        Assert.Equal(speakers, state.Output);
        Assert.True(state.ShowOverlayContext);
        Assert.False(state.ShowOverlaySession);
        Assert.True(state.InCall);
        Assert.True(state.HasSession);
        Assert.Contains("Preset: Call bypass.", ReadPresetFile(folder));

        // End call via manual override -> session EQ resumes cleanly on the new output.
        controller.OverrideCall();
        Assert.False(state.ShowOverlayContext);
        Assert.True(state.ShowOverlaySession);
        Assert.False(state.InCall);
        Assert.True(state.HasSession);
        Assert.Contains("Preset: Rock.", ReadPresetFile(folder));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Player_and_album_changes_with_same_track_key_reevaluate_spoken_mode() => Run((state, controller, _) =>
    {
        var pocketCastsTrack = new TrackInfo("Deep Dive", "Alex Rivera", "Show Feed");
        controller.OnMediaChangedForTesting(pocketCastsTrack, playing: true, app: "PocketCasts");
        Assert.True(state.SpokenMode);
        Assert.Equal("Podcast", state.AudioContext.Label);

        // Switch to Spotify with the exact same artist/title (same CacheKey) and a music album -> clears SpokenMode.
        var spotifyTrack = new TrackInfo("Deep Dive", "Alex Rivera", "Midnight LP");
        controller.OnMediaChangedForTesting(spotifyTrack, playing: true, app: "Spotify");
        Assert.False(state.SpokenMode);
        Assert.Equal(AudioContext.None, state.AudioContext);

        // Late album metadata arriving with "Audiobook" re-evaluates and enables SpokenMode.
        var lateAlbumTrack = new TrackInfo("Deep Dive", "Alex Rivera", "Deep Dive Audiobook");
        controller.OnMediaChangedForTesting(lateAlbumTrack, playing: true, app: "Spotify");
        Assert.True(state.SpokenMode);
        Assert.Equal("Audiobook", state.AudioContext.Label);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Call_interrupts_an_open_calibration_and_invalidates_old_callbacks() => Run((state, controller, folder) =>
    {
        var closed = false;
        controller.RunCalibration(session =>
        {
            session.OutputChanged += () => closed = true;
            Assert.True(session.Audition(DefaultPresets.For(Genre.Metal), DefaultPresets.For(Genre.Flat)));
            controller.UpdateCallContext(TeamsCall, TimeSpan.Zero);
            controller.UpdateCallContext(TeamsCall, TimeSpan.FromSeconds(4));
            Assert.True(closed);
            Assert.False(session.Audition(DefaultPresets.For(Genre.Pop), DefaultPresets.For(Genre.Flat)));
            Assert.Contains("Preset: Call bypass.", ReadPresetFile(folder));
            controller.OverrideCall();
            Assert.False(session.Audition(DefaultPresets.For(Genre.Pop), DefaultPresets.For(Genre.Flat)));
        });
        Assert.True(controller.CanCalibrate);
        Assert.Contains("Preset: Rock.", ReadPresetFile(folder));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Call_preserves_level_and_allows_profile_and_learning_changes() => Run((state, controller, folder) =>
    {
        controller.RunCalibration(session => Assert.True(session.Save(new SoundProfile(1, new double[10]), 1)));
        controller.Learning.SetEnabled(true);
        controller.UpdateCallContext(TeamsCall, TimeSpan.Zero);
        controller.UpdateCallContext(TeamsCall, TimeSpan.FromSeconds(4));
        controller.SetProfilePlayback(true, .55);
        Assert.Equal(.55, state.ProfileIntensity);
        Assert.NotNull(controller.BeginLearningEdit(Genre.Rock, state.Gains));
        Assert.False(controller.CanCalibrate);
        Assert.Contains("Preamp: -5.0 dB", ReadPresetFile(folder));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Strong_spoken_context_survives_late_genre_result_without_learning_rock() => Run((state, controller, _) =>
    {
        var track = new TrackInfo("Interview", "Host", "A Podcast");
        controller.OnMediaChangedForTesting(track, true, "Spotify");
        controller.CompleteGenreLookup(track, new GenreResult(Genre.Rock, [new GenreTag("Rock")]));
        Assert.True(state.SpokenMode);
        Assert.Null(controller.DraftCurrent().Source);
        return Task.CompletedTask;
    });
}

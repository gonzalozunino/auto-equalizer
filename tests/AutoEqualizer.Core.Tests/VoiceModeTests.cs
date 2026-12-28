using AutoEqualizer.Core;
using Xunit;

public class VoiceModeTests
{
    [Fact]
    public void VoicePreset_HasTenBandsValidHeadroomAndPreamp()
    {
        var preset = VoiceMode.VoicePreset;
        Assert.Equal(EqBands.Count, preset.Gains.Count);
        Assert.Equal([-3.5, -2.5, -1.0, 0.0, 0.5, 1.5, 2.5, 2.0, 0.5, -1.0], preset.Gains);
        Assert.Equal(2.5, preset.Headroom, 3);
        Assert.True(preset.Preamp <= -preset.Headroom - EqPreset.SafetyMargin + 0.001);
        Assert.Equal(EqPreset.TargetLoudness, preset.LoudnessChange + preset.Preamp, 3);
    }

    [Fact]
    public void CallBypass_RendersExactZeroAndAttenuatedPreamp()
    {
        var zero = ApoConfig.RenderBypass("Call bypass", 0);
        Assert.Contains("Preset: Call bypass.", zero);
        Assert.Contains("Preamp: 0.0 dB", zero);
        Assert.DoesNotContain("Preamp: -0.0 dB", zero);
        Assert.Contains("GraphicEQ: 31 0.0; 62 0.0; 125 0.0; 250 0.0; 500 0.0; 1000 0.0; 2000 0.0; 4000 0.0; 8000 0.0; 16000 0.0", zero);

        var attenuated = ApoConfig.RenderBypass("Call bypass", 20);
        Assert.Contains("Preset: Call bypass.", attenuated);
        Assert.Contains("Preamp: -20.0 dB", attenuated);
        Assert.Contains("GraphicEQ: 31 0.0; 62 0.0; 125 0.0; 250 0.0; 500 0.0; 1000 0.0; 2000 0.0; 4000 0.0; 8000 0.0; 16000 0.0", attenuated);
    }

    [Fact]
    public void CallBypass_ValidatesLabelAndExtraCut()
    {
        Assert.Throws<ArgumentException>(() => ApoConfig.RenderBypass(""));
        Assert.Throws<ArgumentException>(() => ApoConfig.RenderBypass("   "));
        Assert.Throws<ArgumentOutOfRangeException>(() => ApoConfig.RenderBypass("Call bypass", -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ApoConfig.RenderBypass("Call bypass", double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ApoConfig.RenderBypass("Call bypass", double.PositiveInfinity));
    }

    [Theory]
    [InlineData("ms-teams", "Microsoft Teams")]
    [InlineData("Teams.exe", "Microsoft Teams")]
    [InlineData("zoom", "Zoom")]
    [InlineData("CptHost.EXE", "Zoom")]
    [InlineData("Discord", "Discord")]
    [InlineData("slack", "Slack")]
    [InlineData("Skype", "Skype")]
    [InlineData("webex", "Webex")]
    [InlineData("CiscoCollabHost", "Webex")]
    [InlineData("atmgr", "Webex")]
    [InlineData("FaceTime", "FaceTime")]
    [InlineData("GoToMeeting", "GoTo Meeting")]
    [InlineData("Chime", "Amazon Chime")]
    public void CallDetector_DetectsKnownCallAppsOnMicrophone(string processName, string expectedApp)
    {
        var result = CallDetector.Detect([new ActiveAudioSession(processName, IsCapture: true, IsCommunications: true)]);
        Assert.NotNull(result);
        Assert.Equal(AudioContextKind.Call, result.Kind);
        Assert.Equal("Call", result.Label);
        Assert.Equal($"{expectedApp} is using your microphone", result.Reason);
    }

    [Theory]
    [InlineData("WhatsApp")]
    [InlineData("ms-teams")]
    [InlineData("zoom")]
    [InlineData("discord")]
    public void CallDetector_RenderOnlyNeverTriggersCall(string processName)
    {
        // Shared communications/multimedia endpoint playing a WhatsApp voice message or notification must NOT trigger a call.
        var result = CallDetector.Detect([
            new ActiveAudioSession(processName, IsCapture: false, IsCommunications: true),
            new ActiveAudioSession(processName, IsCapture: false, IsCommunications: false),
        ]);
        Assert.Null(result);
    }

    [Theory]
    [InlineData("chrome", "Chrome")]
    [InlineData("msedge.exe", "Edge")]
    [InlineData("FIREFOX", "Firefox")]
    [InlineData("brave", "Brave")]
    [InlineData("opera", "Opera")]
    [InlineData("vivaldi", "Vivaldi")]
    [InlineData("arc", "Arc")]
    public void CallDetector_BrowserRequiresBothCaptureAndRenderFromSameProcess(string browserProcess, string expectedName)
    {
        // Capture-only (e.g. browser dictation) must NOT trigger a call.
        var captureOnly = CallDetector.Detect([
            new ActiveAudioSession(browserProcess, IsCapture: true, IsCommunications: false),
        ]);
        Assert.Null(captureOnly);

        // Render-only (e.g. YouTube) must NOT trigger a call.
        var renderOnly = CallDetector.Detect([
            new ActiveAudioSession(browserProcess, IsCapture: false, IsCommunications: false),
            new ActiveAudioSession(browserProcess, IsCapture: false, IsCommunications: true),
        ]);
        Assert.Null(renderOnly);

        // Capture in one browser + render in a different browser must NOT trigger a call.
        var otherBrowser = browserProcess.Equals("chrome", StringComparison.OrdinalIgnoreCase) ? "firefox" : "chrome";
        var mismatched = CallDetector.Detect([
            new ActiveAudioSession(browserProcess, IsCapture: true, IsCommunications: false),
            new ActiveAudioSession(otherBrowser, IsCapture: false, IsCommunications: false),
        ]);
        Assert.Null(mismatched);

        // Both capture and render from the same browser process indicates a browser call.
        var both = CallDetector.Detect([
            new ActiveAudioSession(browserProcess, IsCapture: true, IsCommunications: false),
            new ActiveAudioSession(browserProcess, IsCapture: false, IsCommunications: false),
        ]);
        Assert.NotNull(both);
        Assert.Equal(AudioContextKind.Call, both.Kind);
        Assert.Equal($"{expectedName} is using your microphone", both.Reason);
    }

    [Theory]
    [InlineData("AutoEqualizer")]
    [InlineData("AutoEqualizer.exe")]
    [InlineData("obs64")]
    [InlineData("obs32")]
    [InlineData("audacity")]
    [InlineData("NVIDIA Broadcast")]
    public void CallDetector_IgnoresSelfAndRecordingTools(string processName)
    {
        var result = CallDetector.Detect([
            new ActiveAudioSession(processName, IsCapture: true, IsCommunications: true),
            new ActiveAudioSession(processName, IsCapture: false, IsCommunications: true),
        ]);
        Assert.Null(result);
    }

    [Fact]
    public void CallDetector_IgnoresNormalMusicPlayersAndEmptySessions()
    {
        Assert.Null(CallDetector.Detect([]));
        Assert.Null(CallDetector.Detect([
            new ActiveAudioSession("", IsCapture: true, IsCommunications: true),
            new ActiveAudioSession("Spotify", IsCapture: false, IsCommunications: false),
            new ActiveAudioSession("foobar2000", IsCapture: false, IsCommunications: true),
        ]));
    }

    [Fact]
    public void CallDetector_PrefersDirectCallAppCaptureOverBrowserCall()
    {
        var result = CallDetector.Detect([
            new ActiveAudioSession("chrome", IsCapture: true, IsCommunications: false),
            new ActiveAudioSession("chrome", IsCapture: false, IsCommunications: false),
            new ActiveAudioSession("zoom", IsCapture: true, IsCommunications: true),
        ]);
        Assert.NotNull(result);
        Assert.Equal("Zoom is using your microphone", result.Reason);
    }

    [Fact]
    public void CallStateTracker_DebouncesShortWhatsAppMicBurst()
    {
        var tracker = new CallStateTracker();
        var whatsapp = CallDetector.Detect([new ActiveAudioSession("WhatsApp", true, false), new ActiveAudioSession("WhatsApp", false, false)]);
        Assert.NotNull(whatsapp);

        Assert.Equal(AudioContext.None, tracker.Update(whatsapp, TimeSpan.FromSeconds(0)));
        Assert.Equal(AudioContext.None, tracker.Update(whatsapp, TimeSpan.FromSeconds(2)));
        Assert.Equal(AudioContext.None, tracker.Update(whatsapp, TimeSpan.FromSeconds(3.5)));
        // Burst ends before 4s enter delay -> never enters Call.
        Assert.Equal(AudioContext.None, tracker.Update(null, TimeSpan.FromSeconds(3.9)));
        Assert.Equal(AudioContext.None, tracker.Current);
    }

    [Fact]
    public void CallStateTracker_EntersOnSustainedBrowserCallAndHoldsBriefDropout()
    {
        var tracker = new CallStateTracker();
        var chromeCall = CallDetector.Detect([
            new ActiveAudioSession("chrome", IsCapture: true, IsCommunications: false),
            new ActiveAudioSession("chrome", IsCapture: false, IsCommunications: false),
        ]);
        Assert.NotNull(chromeCall);

        Assert.Equal(AudioContext.None, tracker.Update(chromeCall, TimeSpan.FromSeconds(0)));
        Assert.Equal(AudioContext.None, tracker.Update(chromeCall, TimeSpan.FromSeconds(3)));
        var entered = tracker.Update(chromeCall, TimeSpan.FromSeconds(4));
        Assert.Equal(AudioContextKind.Call, entered.Kind);

        // Brief mic dropout (< 4s) stays in Call mode.
        Assert.Equal(AudioContextKind.Call, tracker.Update(null, TimeSpan.FromSeconds(10)).Kind);
        Assert.Equal(AudioContextKind.Call, tracker.Update(null, TimeSpan.FromSeconds(13)).Kind);
        // Mic comes back before 4s exit grace -> stays in Call mode.
        Assert.Equal(AudioContextKind.Call, tracker.Update(chromeCall, TimeSpan.FromSeconds(13.5)).Kind);

        // Sustained absence >= 4s exits Call cleanly.
        Assert.Equal(AudioContextKind.Call, tracker.Update(null, TimeSpan.FromSeconds(20)).Kind);
        Assert.Equal(AudioContextKind.Call, tracker.Update(null, TimeSpan.FromSeconds(23.5)).Kind);
        Assert.Equal(AudioContext.None, tracker.Update(null, TimeSpan.FromSeconds(24)));
    }

    [Fact]
    public void CallStateTracker_ManualOverrideSuppressesCurrentCallAndAutoResetsAfterExitGrace()
    {
        var tracker = new CallStateTracker();
        var teams = CallDetector.Detect([new ActiveAudioSession("ms-teams", IsCapture: true, IsCommunications: true)]);
        Assert.NotNull(teams);

        // Enter call after 4s.
        tracker.Update(teams, TimeSpan.FromSeconds(0));
        Assert.Equal(AudioContextKind.Call, tracker.Update(teams, TimeSpan.FromSeconds(4)).Kind);

        // User overrides -> immediately returns None and stays suppressed while call continues.
        tracker.Override();
        Assert.True(tracker.IsOverridden);
        Assert.Equal(AudioContext.None, tracker.Current);
        Assert.Equal(AudioContext.None, tracker.Update(teams, TimeSpan.FromSeconds(6)));
        Assert.Equal(AudioContext.None, tracker.Update(teams, TimeSpan.FromSeconds(12)));
        Assert.True(tracker.IsOverridden);

        // Call ends -> override stays until ExitGrace (4s) of absence elapses.
        Assert.Equal(AudioContext.None, tracker.Update(null, TimeSpan.FromSeconds(20)));
        Assert.True(tracker.IsOverridden);
        Assert.Equal(AudioContext.None, tracker.Update(null, TimeSpan.FromSeconds(23)));
        Assert.True(tracker.IsOverridden);
        Assert.Equal(AudioContext.None, tracker.Update(null, TimeSpan.FromSeconds(24)));
        Assert.False(tracker.IsOverridden);

        // Future call works normally again.
        Assert.Equal(AudioContext.None, tracker.Update(teams, TimeSpan.FromSeconds(30)));
        Assert.Equal(AudioContextKind.Call, tracker.Update(teams, TimeSpan.FromSeconds(34)).Kind);
    }

    [Fact]
    public void CallStateTracker_ResetClearsActiveAndOverrideState()
    {
        var tracker = new CallStateTracker();
        var zoom = CallDetector.Detect([new ActiveAudioSession("zoom", IsCapture: true, IsCommunications: true)]);
        tracker.Update(zoom, TimeSpan.FromSeconds(0));
        tracker.Update(zoom, TimeSpan.FromSeconds(4));
        Assert.Equal(AudioContextKind.Call, tracker.Current.Kind);

        tracker.Override();
        Assert.True(tracker.IsOverridden);

        tracker.Reset();
        Assert.False(tracker.IsOverridden);
        Assert.Equal(AudioContext.None, tracker.Current);
    }

    [Theory]
    [InlineData("Audible", "Audiobook")]
    [InlineData("audible.exe", "Audiobook")]
    [InlineData("PocketCasts", "Podcast")]
    [InlineData("ApplePodcasts", "Podcast")]
    [InlineData("Overcast", "Podcast")]
    [InlineData("GroverPodcast", "Podcast")]
    [InlineData("Castbox", "Podcast")]
    [InlineData("MyPodcastApp", "Podcast")]
    public void SpokenContentDetector_DetectsKnownPodcastAndAudiobookApps(string playerApp, string expectedLabel)
    {
        var track = new TrackInfo("Chapter 1", "Author");
        var strong = SpokenContentDetector.DetectStrong(track, playerApp);
        Assert.NotNull(strong);
        Assert.Equal(AudioContextKind.Spoken, strong.Kind);
        Assert.Equal(expectedLabel, strong.Label);

        // Dedicated podcast/audiobook apps win even if music tags are passed.
        var withTags = SpokenContentDetector.Detect(track, playerApp, [new GenreTag("Rock")]);
        Assert.NotNull(withTags);
        Assert.Equal(expectedLabel, withTags.Label);
    }

    [Theory]
    [InlineData("Podcasts", "Podcast")]
    [InlineData("Spoken Word", "Voice")]
    [InlineData("Audiobooks", "Audiobook")]
    [InlineData("Talk", "Voice")]
    public void SpokenContentDetector_DetectsSpokenGenreTags(string tag, string expectedLabel)
    {
        var track = new TrackInfo("Daily Briefing", "Newsroom");
        var result = SpokenContentDetector.DetectAfterLookup(track, "Spotify", [new GenreTag(tag)]);
        Assert.NotNull(result);
        Assert.Equal(AudioContextKind.Spoken, result.Kind);
        Assert.Equal(expectedLabel, result.Label);
    }

    [Fact]
    public void SpokenContentDetector_WeakTitlesDeferredUntilAfterLookupAndVetoedByMusicTags()
    {
        var track = new TrackInfo("Episode 1: Introduction", "The Band", "Debut Album");

        // Strong pre-lookup detection does NOT trigger on weak episode titles.
        Assert.Null(SpokenContentDetector.DetectStrong(track, "Spotify"));

        // Explicit music tags (Rock / Pop) veto weak spoken title heuristics.
        Assert.Null(SpokenContentDetector.DetectAfterLookup(track, "Spotify", [new GenreTag("Rock")]));
        Assert.Null(SpokenContentDetector.DetectAfterLookup(track, "Spotify", [new GenreTag("Pop")]));
        Assert.Null(SpokenContentDetector.Detect(track, "Spotify", [new GenreTag("Rock")]));

        // When no music genre tags exist, weak title heuristic applies after lookup.
        var after = SpokenContentDetector.DetectAfterLookup(track, "Spotify", []);
        Assert.NotNull(after);
        Assert.Equal(AudioContextKind.Spoken, after.Kind);
        Assert.Equal("Podcast", after.Label);
    }

    [Fact]
    public void SpokenContentDetector_PlayerAndLateAlbumChangesReevaluateCleanly()
    {
        var pocketCastsTrack = new TrackInfo("Shared Title", "Shared Artist", "Show Album");
        var spotifyTrack = new TrackInfo("Shared Title", "Shared Artist", "Music Album");

        Assert.NotNull(SpokenContentDetector.DetectStrong(pocketCastsTrack, "PocketCasts"));
        Assert.Null(SpokenContentDetector.DetectStrong(spotifyTrack, "Spotify"));

        // Late album metadata arriving for the same artist/title.
        var beforeAlbum = new TrackInfo("Chapter 3", "James Clear", "");
        var afterAlbum = new TrackInfo("Chapter 3", "James Clear", "Atomic Habits Audiobook");
        Assert.Null(SpokenContentDetector.DetectStrong(beforeAlbum, "Spotify"));
        var detected = SpokenContentDetector.DetectStrong(afterAlbum, "Spotify");
        Assert.NotNull(detected);
        Assert.Equal("Audiobook", detected.Label);
    }

    [Fact]
    public void SpokenContentDetector_DoesNotHijackMusicWhenMusicGenreTagIsPresent()
    {
        var track = new TrackInfo("Episode 4: The Finale", "Symphonic Band", "Podcast Album");
        var result = SpokenContentDetector.Detect(track, "Spotify", [new GenreTag("Rock"), new GenreTag("Spoken Word")]);
        Assert.Null(result);
    }

    [Fact]
    public void SpokenContentDetector_DoesNotTriggerOnComedyTagAlone()
    {
        var track = new TrackInfo("Funny Song", "Weird Al Yankovic", "Comedy Album");
        Assert.Null(SpokenContentDetector.Detect(track, "Spotify", [new GenreTag("Comedy")]));
    }

    [Theory]
    [InlineData("How Audio Works", "Lex Fridman Podcast", "", "Podcast")]
    [InlineData("Chapter 3", "James Clear", "Atomic Habits Audiobook", "Audiobook")]
    [InlineData("Design Matters Podcast", "Debbie Millman", "", "Podcast")]
    [InlineData("Episode 42: Acoustic Engineering", "Sound Lab", "", "Podcast")]
    [InlineData("Ep. 105 - Interview with Guest", "Tech Show", "", "Podcast")]
    [InlineData("Ep 7: Weekly Roundup", "Morning Desk", "", "Podcast")]
    [InlineData("#412 - Guest Name", "The Talk Show", "", "Podcast")]
    [InlineData("#12: Deep Dive", "Science Weekly", "Science Weekly", "Podcast")]
    public void SpokenContentDetector_DetectsSpokenMetadataHeuristics(
        string title, string artist, string album, string expectedLabel)
    {
        var result = SpokenContentDetector.Detect(new TrackInfo(title, artist, album), "Spotify");
        Assert.NotNull(result);
        Assert.Equal(AudioContextKind.Spoken, result.Kind);
        Assert.Equal(expectedLabel, result.Label);
    }

    [Theory]
    [InlineData("Bohemian Rhapsody", "Queen", "A Night at the Opera")]
    [InlineData("Get Lucky", "Daft Punk", "Random Access Memories")]
    [InlineData("Take Five", "Dave Brubeck", "Time Out")]
    [InlineData("Podcast", "The Strokes", "Is This It")]
    [InlineData("Midnight Drive", "Podcast", "Neon Nights")]
    [InlineData("Sunset Boulevard", "Chillwave Artist", "Summer EP")]
    [InlineData("Summer EP 2024", "Indie Band", "Singles")]
    [InlineData("#1", "Aphex Twin", "Selected Ambient Works")]
    [InlineData("Track #3", "Ambient Project", "Demo")]
    public void SpokenContentDetector_DoesNotFalsePositiveOnMusic(string title, string artist, string album)
    {
        Assert.Null(SpokenContentDetector.Detect(new TrackInfo(title, artist, album), "Spotify"));
    }

    [Theory]
    [InlineData("Main Theme (From Episode 1)")]
    [InlineData("Duel of the Fates (Episode 1)")]
    [InlineData("Night Drive EP 2")]
    public void Song_titles_do_not_trigger_episode_mode(string title) =>
        Assert.Null(SpokenContentDetector.DetectAfterLookup(new TrackInfo(title, "Artist"), "Spotify", []));

    [Theory]
    [InlineData("WhatsApp")]
    [InlineData("Telegram")]
    [InlineData("Signal")]
    public void Messaging_requires_duplex_audio(string app)
    {
        Assert.Null(CallDetector.Detect([new(app, true, false)]));
        Assert.NotNull(CallDetector.Detect([new(app, true, false), new(app, false, false)]));
    }
}

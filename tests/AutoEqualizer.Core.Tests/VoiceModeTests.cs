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
    public void CallBypass_RendersZeroDbPreampAndFlatCurve()
    {
        var text = ApoConfig.RenderBypass();
        Assert.Contains("Preset: Call bypass.", text);
        Assert.Contains("Preamp: 0.0 dB", text);
        Assert.Contains("GraphicEQ: 31 0.0; 62 0.0; 125 0.0; 250 0.0; 500 0.0; 1000 0.0; 2000 0.0; 4000 0.0; 8000 0.0; 16000 0.0", text);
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
    [InlineData("WhatsApp", "WhatsApp")]
    [InlineData("Telegram", "Telegram")]
    [InlineData("Signal", "Signal")]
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
    [InlineData("ms-teams", "Microsoft Teams")]
    [InlineData("zoom", "Zoom")]
    [InlineData("discord", "Discord")]
    public void CallDetector_DetectsKnownCallAppsOnCommunicationsRender(string processName, string expectedApp)
    {
        var result = CallDetector.Detect([new ActiveAudioSession(processName, IsCapture: false, IsCommunications: true)]);
        Assert.NotNull(result);
        Assert.Equal(AudioContextKind.Call, result.Kind);
        Assert.Equal($"Active call in {expectedApp}", result.Reason);
    }

    [Theory]
    [InlineData("chrome", "Chrome")]
    [InlineData("msedge.exe", "Edge")]
    [InlineData("FIREFOX", "Firefox")]
    [InlineData("brave", "Brave")]
    [InlineData("opera", "Opera")]
    [InlineData("vivaldi", "Vivaldi")]
    [InlineData("arc", "Arc")]
    public void CallDetector_DetectsBrowserOnlyWhenCapturingMicrophone(string browserProcess, string expectedName)
    {
        var capture = CallDetector.Detect([new ActiveAudioSession(browserProcess, IsCapture: true, IsCommunications: false)]);
        Assert.NotNull(capture);
        Assert.Equal(AudioContextKind.Call, capture.Kind);
        Assert.Equal($"{expectedName} is using your microphone", capture.Reason);

        var playbackOnly = CallDetector.Detect([
            new ActiveAudioSession(browserProcess, IsCapture: false, IsCommunications: false),
            new ActiveAudioSession(browserProcess, IsCapture: false, IsCommunications: true),
        ]);
        Assert.Null(playbackOnly);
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
    public void CallDetector_PrefersDirectCallAppCaptureOverBrowserCapture()
    {
        var result = CallDetector.Detect([
            new ActiveAudioSession("chrome", IsCapture: true, IsCommunications: false),
            new ActiveAudioSession("zoom", IsCapture: true, IsCommunications: true),
        ]);
        Assert.NotNull(result);
        Assert.Equal("Zoom is using your microphone", result.Reason);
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
        var result = SpokenContentDetector.Detect(track, playerApp);
        Assert.NotNull(result);
        Assert.Equal(AudioContextKind.Spoken, result.Kind);
        Assert.Equal(expectedLabel, result.Label);
    }

    [Theory]
    [InlineData("Podcasts", "Podcast")]
    [InlineData("Spoken Word", "Voice")]
    [InlineData("Audiobooks", "Audiobook")]
    [InlineData("Talk", "Voice")]
    public void SpokenContentDetector_DetectsSpokenGenreTags(string tag, string expectedLabel)
    {
        var track = new TrackInfo("Daily Briefing", "Newsroom");
        var result = SpokenContentDetector.Detect(track, "Spotify", [new GenreTag(tag)]);
        Assert.NotNull(result);
        Assert.Equal(AudioContextKind.Spoken, result.Kind);
        Assert.Equal(expectedLabel, result.Label);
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
}

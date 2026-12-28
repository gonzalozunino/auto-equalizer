using System.Text.RegularExpressions;

namespace AutoEqualizer.Core;

/// <summary>Special listening context that temporarily overrides normal music EQ.</summary>
public enum AudioContextKind
{
    None,
    Call,
    Spoken,
}

/// <summary>Active call or spoken-word context detected from Windows session or track metadata.</summary>
public sealed record AudioContext(AudioContextKind Kind, string Label, string Reason)
{
    public static AudioContext None { get; } = new(AudioContextKind.None, "", "");

    public bool IsActive => Kind != AudioContextKind.None;
}

/// <summary>Read-only metadata about an active Windows audio session. Never contains audio samples.</summary>
public sealed record ActiveAudioSession(string ProcessName, bool IsCapture, bool IsCommunications);

/// <summary>Voice clarity preset and call bypass curve for Smart Call &amp; Voice Mode.</summary>
public static class VoiceMode
{
    /// <summary>
    /// Natural vocal clarity curve: trims low rumble (31-125 Hz) and gently lifts vocal presence (1-4 kHz)
    /// without sibilant harshness.
    /// </summary>
    public static EqPreset VoicePreset { get; } =
        EqPreset.Create(Genre.Flat, -3.5, -2.5, -1.0, 0.0, 0.5, 1.5, 2.5, 2.0, 0.5, -1.0);

    /// <summary>Flat curve used when EQ is bypassed for a call.</summary>
    public static EqPreset CallBypassPreset { get; } = DefaultPresets.For(Genre.Flat);
}

/// <summary>
/// Pure, platform-independent classifier that detects active voice/video calls from Windows audio session metadata.
/// </summary>
public static class CallDetector
{
    private static readonly Dictionary<string, string> KnownCallApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ms-teams"] = "Microsoft Teams",
        ["teams"] = "Microsoft Teams",
        ["msteams"] = "Microsoft Teams",
        ["zoom"] = "Zoom",
        ["cpthost"] = "Zoom",
        ["discord"] = "Discord",
        ["slack"] = "Slack",
        ["skype"] = "Skype",
        ["skypeapp"] = "Skype",
        ["lync"] = "Skype",
        ["webex"] = "Webex",
        ["ciscocollabhost"] = "Webex",
        ["atmgr"] = "Webex",
        ["facetime"] = "FaceTime",
        ["gotomeeting"] = "GoTo Meeting",
        ["chime"] = "Amazon Chime",
    };

    private static readonly Dictionary<string, string> DuplexApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["whatsapp"] = "WhatsApp",
        ["telegram"] = "Telegram",
        ["signal"] = "Signal",
        ["chrome"] = "Chrome",
        ["msedge"] = "Edge",
        ["firefox"] = "Firefox",
        ["brave"] = "Brave",
        ["opera"] = "Opera",
        ["vivaldi"] = "Vivaldi",
        ["arc"] = "Arc",
    };

    // Never treat our own Sound Assistant mic listening or recording/streaming tools as a call.
    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "autoequalizer",
        "obs64",
        "obs32",
        "obs",
        "audacity",
        "nvidia broadcast",
        "nvidiabroadcast",
    };

    /// <summary>
    /// Returns an active call context if session metadata indicates a real call, otherwise null.
    /// Render-only sessions never trigger a call (prevents notifications or voice messages on shared endpoints).
    /// Known call apps require active microphone capture; messaging apps and browsers require capture and render from the same app.
    /// </summary>
    public static AudioContext? Detect(IEnumerable<ActiveAudioSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        List<string>? duplexCaptures = null;
        HashSet<string>? duplexRenders = null;

        foreach (var session in sessions)
        {
            var process = NormalizeProcessName(session.ProcessName);
            if (process.Length == 0 || IgnoredProcesses.Contains(process)) continue;

            if (KnownCallApps.TryGetValue(process, out var callApp))
            {
                if (session.IsCapture)
                    return new AudioContext(AudioContextKind.Call, "Call", $"{callApp} is using your microphone");

                // Render-only never triggers a call.
                continue;
            }

            if (DuplexApps.ContainsKey(process))
            {
                if (session.IsCapture)
                {
                    duplexCaptures ??= [];
                    if (!duplexCaptures.Contains(process, StringComparer.OrdinalIgnoreCase))
                        duplexCaptures.Add(process);
                }
                else
                {
                    duplexRenders ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    duplexRenders.Add(process);
                }
            }
        }

        if (duplexCaptures is not null && duplexRenders is not null)
        {
            foreach (var process in duplexCaptures)
            {
                if (duplexRenders.Contains(process))
                    return new AudioContext(AudioContextKind.Call, "Call", $"{DuplexApps[process]} is using your microphone");
            }
        }

        return null;
    }

    private static string NormalizeProcessName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var trimmed = name.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return trimmed.Trim();
    }
}

/// <summary>
/// Pure, time-injected state machine for call detection with entry debounce, dropout hold, and manual override.
/// </summary>
public sealed class CallStateTracker
{
    public static readonly TimeSpan DefaultEnterDelay = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan DefaultExitGrace = TimeSpan.FromSeconds(4);

    private TimeSpan? _candidateSince;
    private TimeSpan? _absentSince;

    public CallStateTracker(TimeSpan? enterDelay = null, TimeSpan? exitGrace = null)
    {
        EnterDelay = enterDelay ?? DefaultEnterDelay;
        ExitGrace = exitGrace ?? DefaultExitGrace;
    }

    public TimeSpan EnterDelay { get; }
    public TimeSpan ExitGrace { get; }

    public AudioContext Current { get; private set; } = AudioContext.None;
    public bool IsOverridden { get; private set; }

    public AudioContext Update(AudioContext? detected, TimeSpan now)
    {
        if (detected is { Kind: AudioContextKind.Call })
        {
            _absentSince = null;

            if (IsOverridden)
            {
                Current = AudioContext.None;
                return Current;
            }

            if (Current.Kind == AudioContextKind.Call)
            {
                Current = detected;
                return Current;
            }

            _candidateSince ??= now;
            if (now - _candidateSince.Value >= EnterDelay)
            {
                Current = detected;
                _candidateSince = null;
            }
            return Current;
        }

        _candidateSince = null;

        if (IsOverridden)
        {
            _absentSince ??= now;
            if (now - _absentSince.Value >= ExitGrace)
            {
                IsOverridden = false;
                _absentSince = null;
            }
            Current = AudioContext.None;
            return Current;
        }

        if (Current.Kind == AudioContextKind.Call)
        {
            _absentSince ??= now;
            if (now - _absentSince.Value >= ExitGrace)
            {
                Current = AudioContext.None;
                _absentSince = null;
            }
            return Current;
        }

        _absentSince = null;
        Current = AudioContext.None;
        return Current;
    }

    /// <summary>
    /// Manually overrides the current active call, immediately returning to normal EQ until the call
    /// stays absent for <see cref="ExitGrace"/>.
    /// </summary>
    public void Override()
    {
        if (Current.Kind != AudioContextKind.Call) return;
        IsOverridden = true;
        Current = AudioContext.None;
        _candidateSince = null;
        _absentSince = null;
    }

    /// <summary>Clears all call detection, debounce, and override state.</summary>
    public void Reset()
    {
        Current = AudioContext.None;
        IsOverridden = false;
        _candidateSince = null;
        _absentSince = null;
    }
}

/// <summary>
/// Pure, platform-independent classifier that conservatively detects podcasts, audiobooks, and spoken audio
/// without hijacking normal music playback.
/// </summary>
public static partial class SpokenContentDetector
{
    private static readonly string[] AudiobookApps = ["audible"];
    private static readonly string[] PodcastApps =
    [
        "pocketcasts",
        "pocket casts",
        "applepodcasts",
        "apple podcasts",
        "overcast",
        "groverpodcast",
        "grover podcast",
        "castbox",
        "podcast",
    ];

    private static readonly HashSet<string> SpokenTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "podcasts",
        "podcast",
        "spoken word",
        "audiobooks",
        "audiobook",
        "talk",
        "talk radio",
        "news & politics",
    };

    /// <summary>
    /// Strong spoken-content signals safe to apply immediately before online genre lookup:
    /// dedicated podcast/audiobook apps or explicit "podcast"/"audiobook" metadata.
    /// </summary>
    public static AudioContext? DetectStrong(TrackInfo? track, string? playerApp)
    {
        if (DetectFromApp(playerApp) is { } fromApp) return fromApp;
        if (track is null || track.IsEmpty) return null;
        return DetectStrongFromTrack(track);
    }

    /// <summary>
    /// Post-lookup spoken-content signals: explicit spoken genre tags and weak episode-style title heuristics.
    /// Explicit music genre tags veto weak spoken heuristics.
    /// </summary>
    public static AudioContext? DetectAfterLookup(TrackInfo? track, string? playerApp, IReadOnlyList<GenreTag>? tags)
    {
        if (tags is { Count: > 0 } && GenreClassifier.Classify(tags) is not null)
            return null;

        if (tags is { Count: > 0 } && DetectFromTags(tags) is { } fromTags)
            return fromTags;

        if (track is null || track.IsEmpty) return null;
        return DetectWeakFromTrack(track);
    }

    /// <summary>Returns a spoken-audio context if the player, tags, or metadata clearly indicate spoken content.</summary>
    public static AudioContext? Detect(TrackInfo? track, string? playerApp, IReadOnlyList<GenreTag>? tags = null)
    {
        if (DetectFromApp(playerApp) is { } fromApp) return fromApp;

        var hasMusicGenre = tags is { Count: > 0 } && GenreClassifier.Classify(tags) is not null;
        if (hasMusicGenre) return null;

        return DetectStrong(track, playerApp) ?? DetectAfterLookup(track, playerApp, tags);
    }

    private static AudioContext? DetectFromApp(string? playerApp)
    {
        if (string.IsNullOrWhiteSpace(playerApp)) return null;
        var app = playerApp.Trim().ToLowerInvariant();
        if (app.EndsWith(".exe", StringComparison.Ordinal)) app = app[..^4];

        foreach (var candidate in AudiobookApps)
        {
            if (app.Contains(candidate, StringComparison.Ordinal))
                return new AudioContext(AudioContextKind.Spoken, "Audiobook", "Audiobook player detected");
        }

        foreach (var candidate in PodcastApps)
        {
            if (app.Contains(candidate, StringComparison.Ordinal))
                return new AudioContext(AudioContextKind.Spoken, "Podcast", "Podcast player detected");
        }

        return null;
    }

    private static AudioContext? DetectFromTags(IReadOnlyList<GenreTag> tags)
    {
        foreach (var tag in tags)
        {
            var name = tag.Name.Trim();
            if (!SpokenTags.Contains(name)) continue;

            if (name.Contains("audiobook", StringComparison.OrdinalIgnoreCase))
                return new AudioContext(AudioContextKind.Spoken, "Audiobook", "Audiobook detected");
            if (name.Contains("podcast", StringComparison.OrdinalIgnoreCase))
                return new AudioContext(AudioContextKind.Spoken, "Podcast", "Podcast detected");
            return new AudioContext(AudioContextKind.Spoken, "Voice", "Spoken audio detected");
        }
        return null;
    }

    private static AudioContext? DetectStrongFromTrack(TrackInfo track)
    {
        var title = track.Title.Trim();
        var artist = track.Artist.Trim();
        var album = track.Album.Trim();

        // Explicit audiobook indicator in title or album.
        if (AudiobookWord().IsMatch(title) || AudiobookWord().IsMatch(album))
            return new AudioContext(AudioContextKind.Spoken, "Audiobook", "Audiobook detected");

        // Explicit podcast indicator in album or multi-word show/artist name (e.g. "Lex Fridman Podcast").
        if (PodcastWord().IsMatch(album) || (HasMultipleWords(artist) && PodcastWord().IsMatch(artist)))
            return new AudioContext(AudioContextKind.Spoken, "Podcast", "Podcast detected");

        // Multi-word title containing "podcast" (avoids a one-word song titled "Podcast").
        if (HasMultipleWords(title) && PodcastWord().IsMatch(title))
            return new AudioContext(AudioContextKind.Spoken, "Podcast", "Podcast detected");

        return null;
    }

    private static AudioContext? DetectWeakFromTrack(TrackInfo track)
    {
        var title = track.Title.Trim();
        var artist = track.Artist.Trim();
        var album = track.Album.Trim();

        // Episode marker in title ("Episode 42: ...", "Ep. 105 - ...", "Ep 7: ...").
        // Ignore 4-digit years after bare "ep " (e.g. "Summer EP 2024").
        if (EpisodeInTitle().Match(title) is { Success: true } ep)
        {
            var prefix = ep.Groups["prefix"].Value;
            var number = ep.Groups["num"].Value;
            var looksLikeYearRelease = prefix.Equals("ep", StringComparison.OrdinalIgnoreCase) &&
                                       !ep.Value.Contains('.') && !ep.Value.Contains('#') &&
                                       number.Length == 4 && (number.StartsWith("19") || number.StartsWith("20"));
            if (!looksLikeYearRelease)
                return new AudioContext(AudioContextKind.Spoken, "Podcast", "Podcast episode detected");
        }

        // Spotify podcast convention: "#412 - Guest Name" or "#12: Topic" with empty album or album == artist.
        if ((album.Length == 0 || album.Equals(artist, StringComparison.OrdinalIgnoreCase)) &&
            SpotifyEpisodePrefix().IsMatch(title))
        {
            return new AudioContext(AudioContextKind.Spoken, "Podcast", "Podcast episode detected");
        }

        return null;
    }

    private static bool HasMultipleWords(string value) =>
        value.IndexOf(' ') > 0;

    [GeneratedRegex(@"\baudiobooks?\b", RegexOptions.IgnoreCase)]
    private static partial Regex AudiobookWord();

    [GeneratedRegex(@"\bpodcasts?\b", RegexOptions.IgnoreCase)]
    private static partial Regex PodcastWord();

    [GeneratedRegex(@"^(?<prefix>episode|ep\.?)\s*#?(?<num>\d{1,4})\s*[-–—:]\s*\S", RegexOptions.IgnoreCase)]
    private static partial Regex EpisodeInTitle();

    [GeneratedRegex(@"^#\d{1,4}\s*[-–—:]\s*\S", RegexOptions.IgnoreCase)]
    private static partial Regex SpotifyEpisodePrefix();
}

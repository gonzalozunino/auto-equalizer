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
        ["whatsapp"] = "WhatsApp",
        ["telegram"] = "Telegram",
        ["signal"] = "Signal",
        ["facetime"] = "FaceTime",
        ["gotomeeting"] = "GoTo Meeting",
        ["chime"] = "Amazon Chime",
    };

    private static readonly Dictionary<string, string> KnownBrowsers = new(StringComparer.OrdinalIgnoreCase)
    {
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

    /// <summary>Returns an active call context if any session indicates a call, otherwise null.</summary>
    public static AudioContext? Detect(IEnumerable<ActiveAudioSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        AudioContext? browserCapture = null;
        AudioContext? commsCall = null;

        foreach (var session in sessions)
        {
            var process = NormalizeProcessName(session.ProcessName);
            if (process.Length == 0 || IgnoredProcesses.Contains(process)) continue;

            if (KnownCallApps.TryGetValue(process, out var callApp))
            {
                if (session.IsCapture)
                    return new AudioContext(AudioContextKind.Call, "Call", $"{callApp} is using your microphone");

                if (session.IsCommunications && commsCall is null)
                    commsCall = new AudioContext(AudioContextKind.Call, "Call", $"Active call in {callApp}");
                continue;
            }

            if (session.IsCapture && browserCapture is null && KnownBrowsers.TryGetValue(process, out var browser))
                browserCapture = new AudioContext(AudioContextKind.Call, "Call", $"{browser} is using your microphone");
        }

        return browserCapture ?? commsCall;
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

    /// <summary>Returns a spoken-audio context if the player, tags, or metadata clearly indicate spoken content.</summary>
    public static AudioContext? Detect(TrackInfo? track, string? playerApp, IReadOnlyList<GenreTag>? tags = null)
    {
        if (DetectFromApp(playerApp) is { } fromApp) return fromApp;

        var hasMusicGenre = tags is { Count: > 0 } && GenreClassifier.Classify(tags) is not null;

        if (!hasMusicGenre && tags is { Count: > 0 } && DetectFromTags(tags) is { } fromTags)
            return fromTags;

        if (track is null || track.IsEmpty || hasMusicGenre) return null;

        return DetectFromTrack(track);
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

    private static AudioContext? DetectFromTrack(TrackInfo track)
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

    [GeneratedRegex(@"\b(?<prefix>episode|ep\.?)\s*#?(?<num>\d{1,4})\b", RegexOptions.IgnoreCase)]
    private static partial Regex EpisodeInTitle();

    [GeneratedRegex(@"^#\d{1,4}\s*[-–—:]\s*\S", RegexOptions.IgnoreCase)]
    private static partial Regex SpotifyEpisodePrefix();
}

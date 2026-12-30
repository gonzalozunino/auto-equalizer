using System.Diagnostics;
using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.Services;

public enum EarStatus
{
    /// <summary>The user hasn't turned listening on.</summary>
    Off,
    /// <summary>Waiting for the music to play.</summary>
    Paused,
    /// <summary>Waiting for a call to end: in a browser, the call would be heard too.</summary>
    InCall,
    Listening,
    Ready,
    /// <summary>The song plays, but not where the app can hear it.</summary>
    CantHear,
    /// <summary>The sound stopped coming after some was heard. There may be a reading already.</summary>
    Interrupted,
}

/// <summary>What the app knows about the sound of the playing song.</summary>
/// <param name="Progress">From 0 to 1, how much of the music needed for the first answer was heard.</param>
public sealed record SongEar(EarStatus Status, double Progress = 0, SongReading? Reading = null)
{
    public string Label => Status switch
    {
        EarStatus.Off or EarStatus.Paused => "What's in this song?",
        EarStatus.InCall => "Not listening during your call",
        EarStatus.CantHear => "No reading here",
        EarStatus.Interrupted => Reading?.Headline ?? "Listening stopped",
        EarStatus.Ready => Reading!.Headline,
        _ => "Listening…",
    };
}

/// <summary>Feeds a <see cref="SongListener"/> with what the player plays, and reports once a second.</summary>
internal sealed class SongMonitor : IDisposable
{
    /// <param name="Quiet">Seconds since the player last made a sound.</param>
    public readonly record struct Report(double Seconds, SongReading? Reading, double Quiet);

    /// <summary>The player often announces a song a moment before the previous one fades out.</summary>
    private const int SkippedFrames = SongListener.Rate * 2;

    private readonly SongListener _listener;
    private readonly Action<Report> _report;
    private readonly MusicCapture _capture;
    private int _skip;
    private long _lastSound = Stopwatch.GetTimestamp(), _lastReport = Stopwatch.GetTimestamp();

    /// <param name="report">Called on another thread, like <paramref name="failed"/>.</param>
    public SongMonitor(string player, SongListener listener, Action<Report> report, Action failed)
    {
        _listener = listener;
        _report = report;
        lock (listener)
        {
            _skip = listener.Seconds == 0 ? SkippedFrames : 0;
            listener.Break(); // It wasn't heard since the last time.
        }
        _capture = new MusicCapture(player, Hear, failed);
    }

    private void Hear(ReadOnlySpan<float> stereo)
    {
        if (stereo.ContainsAnyExceptInRange(-0.0001f, 0.0001f)) _lastSound = Stopwatch.GetTimestamp();
        var skipped = Math.Min(_skip, stereo.Length / 2);
        _skip -= skipped;
        // The thread of a monitor that was just closed can still be here.
        lock (_listener)
        {
            _listener.Push(stereo[(skipped * 2)..]);
            if (Stopwatch.GetElapsedTime(_lastReport) < TimeSpan.FromSeconds(1)) return;
            _lastReport = Stopwatch.GetTimestamp();
            _report(new Report(_listener.Seconds, _listener.Read(), Stopwatch.GetElapsedTime(_lastSound).TotalSeconds));
        }
    }

    public void Dispose() => _capture.Dispose();
}

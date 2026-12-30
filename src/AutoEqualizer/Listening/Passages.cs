using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;

namespace AutoEqualizer.Listening;

/// <summary>
/// Four seconds of the playing song. The player jumps back to them, so nothing is recorded. The start is a time in one song,
/// so the player is never asked to jump once another one plays.
/// </summary>
internal sealed class SongPassage : IPassage
{
    private readonly Func<TimeSpan, Task<bool>?> _jump;
    private readonly TimeSpan _last; // The latest start that doesn't reach the end of the song.
    private TimeSpan _start;
    private bool _disposed;
    private volatile bool _refused;

    /// <param name="jump">Asks the player to go to a moment of the song. Null if the song doesn't play there anymore.</param>
    internal SongPassage(Func<TimeSpan, Task<bool>?> jump, TimeSpan now, TimeSpan last)
    {
        (_jump, _last) = (jump, last);
        _start = Within(now - ComparisonPlayer.Length); // What was just heard.
    }

    /// <summary>Null if the player can't jump, or if the song is too short.</summary>
    public static SongPassage? Of(MediaWatcher media) =>
        media.Position() is { } at && at.End - 2 * ComparisonPlayer.Length is { Ticks: > 0 } last
            ? new SongPassage(position => media.JumpAsync(at.Song, position), at.Position, last) : null;

    /// <summary>Measured with Spotify: 0.2 s, every time.</summary>
    public TimeSpan Delay => TimeSpan.FromMilliseconds(200);

    public bool Restart()
    {
        if (_disposed || _refused || _jump(_start) is not { } jump) return false;
        _ = AnswerAsync(jump);
        return true;
    }

    /// <summary>A late answer only says something about this passage, which nobody plays once it's disposed.</summary>
    private async Task AnswerAsync(Task<bool> jump)
    {
        if (!await jump) _refused = true;
    }

    public bool Failed => _refused;
    public TimeSpan? Start => _start;

    public void Next()
    {
        var next = _start + ComparisonPlayer.Length;
        _start = next > _last ? TimeSpan.Zero : next;
    }

    private TimeSpan Within(TimeSpan start) => start < TimeSpan.Zero ? TimeSpan.Zero : start > _last ? _last : start;

    public void Dispose() => _disposed = true;
}

/// <summary>The app's own four seconds, the same as in My Sound, for when no music plays. Equalizer APO applies what is compared.</summary>
internal sealed class SamplePassage : IPassage
{
    private readonly ReferencePlayer _player;
    private volatile bool _failed;

    public SamplePassage(Guid endpoint) => _player = new ReferencePlayer(endpoint, () => _failed = true);

    /// <summary>The silence before it starts over.</summary>
    public TimeSpan Delay => TimeSpan.FromMilliseconds(250);
    public bool Restart() => !_failed && _player.Play();
    public bool Failed => _failed;
    public void Next() { }
    public void Dispose() => _player.Dispose();
}

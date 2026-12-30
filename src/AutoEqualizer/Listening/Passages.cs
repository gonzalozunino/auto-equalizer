using AutoEqualizer.Services;
using AutoEqualizer.SoundDna;

namespace AutoEqualizer.Listening;

/// <summary>Four seconds of the playing song. The player jumps back to them, so nothing is recorded.</summary>
internal sealed class SongPassage : IPassage
{
    private readonly MediaWatcher _media;
    private readonly TimeSpan _last; // The latest start that doesn't reach the end of the song.
    private TimeSpan _start;
    private volatile bool _refused;

    private SongPassage(MediaWatcher media, TimeSpan now, TimeSpan last)
    {
        (_media, _last) = (media, last);
        _start = Within(now - ComparisonPlayer.Length); // What was just heard.
    }

    /// <summary>Null if the player can't jump, or if the song is too short.</summary>
    public static SongPassage? Of(MediaWatcher media) =>
        media.Position() is { } at && at.End - 2 * ComparisonPlayer.Length is { Ticks: > 0 } last ? new SongPassage(media, at.Position, last) : null;

    /// <summary>Measured with Spotify: 0.2 s, every time.</summary>
    public TimeSpan Delay => TimeSpan.FromMilliseconds(200);

    public bool Restart()
    {
        if (_refused) return false;
        _ = JumpAsync();
        return true;
    }

    private async Task JumpAsync()
    {
        if (!await _media.JumpAsync(_start)) _refused = true;
    }

    public void Next()
    {
        var next = _start + ComparisonPlayer.Length;
        _start = next > _last ? TimeSpan.Zero : next;
    }

    private TimeSpan Within(TimeSpan start) => start < TimeSpan.Zero ? TimeSpan.Zero : start > _last ? _last : start;

    public void Dispose() { }
}

/// <summary>The app's own four seconds, the same as in My Sound, for when no music plays. Equalizer APO applies what is compared.</summary>
internal sealed class SamplePassage : IPassage
{
    private readonly ReferencePlayer _player;
    private volatile bool _failed;

    public SamplePassage(Guid endpoint) => _player = new ReferencePlayer(endpoint, () => _failed = true);

    /// <summary>The silence before it starts over.</summary>
    public TimeSpan Delay => TimeSpan.FromMilliseconds(250);
    public bool Restart() => !_failed && _player.Play(null, 0, restart: true);
    public void Next() { }
    public void Dispose() => _player.Dispose();
}

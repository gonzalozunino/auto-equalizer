using System.Diagnostics;
using System.Windows.Threading;

namespace AutoEqualizer.Listening;

/// <summary>Four seconds of sound that can start again whenever a side of a comparison starts.</summary>
public interface IPassage : IDisposable
{
    /// <summary>How long until it's heard from its start.</summary>
    TimeSpan Delay { get; }

    /// <summary>Starts it over. False if it can't anymore.</summary>
    bool Restart();

    /// <summary>Goes on to the next four seconds, for another round.</summary>
    void Next();

    /// <summary>It broke after it started: the player didn't jump, or the sample stopped sounding.</summary>
    bool Failed => false;

    /// <summary>Where in the song it starts, if it's from one.</summary>
    TimeSpan? Start => null;
}

/// <summary>
/// Plays the two sides of a comparison: the same four seconds on both, one after the other by itself or when the user asks,
/// and it knows if each one was heard for long enough to answer. It has no screen and doesn't know what is compared. If the
/// player can't jump back, the music just goes on. For the UI thread.
///
/// The passage and what was heard belong to one source: a song in a player, or the app's own sample. As soon as something else
/// plays, nobody can answer and nothing jumps. If it goes on for a moment, both start over with the new source.
/// </summary>
public sealed class ComparisonPlayer : IDisposable
{
    public static readonly TimeSpan Length = TimeSpan.FromSeconds(4);
    /// <summary>Each side must be heard for this long before answering.</summary>
    public static readonly TimeSpan Least = TimeSpan.FromSeconds(2);
    /// <summary>Some players say for a moment that they stopped when they jump.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(700);
    /// <summary>A song that just started may still say where the last one was.</summary>
    private static readonly TimeSpan NewSong = TimeSpan.FromSeconds(2);

    private readonly bool _needsMusic;
    private readonly Func<string?> _music;
    private readonly Func<bool, IPassage?> _open;
    private readonly Action<bool> _active;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private Func<bool, bool>? _play;
    private IPassage? _passage;
    private string? _source; // What the passage and what was heard are about. Null is the app's own sample, or nothing yet.
    private bool _lost; // Something else plays, but maybe only for a moment.
    private bool _waits; // The side in Playing was chosen meanwhile, so its passage hasn't started over.
    private bool _opened, _live, _disposed;
    private bool? _resume; // The side that goes on when the music does.
    private TimeSpan _since, _delay, _heardA, _heardB;
    private TimeSpan _from; // What was heard of this side before the last change doesn't count.
    private TimeSpan? _check, _openFrom;

    /// <param name="needsMusic">There's nothing to compare while no song plays.</param>
    /// <param name="music">Which song plays, or null if none does.</param>
    /// <param name="open">Finds four seconds of the playing music (true) or of the app's own sample. Null if it can't.</param>
    /// <param name="active">A comparison starts or stops playing.</param>
    public ComparisonPlayer(bool needsMusic, Func<string?> music, Func<bool, IPassage?> open, Action<bool> active)
    {
        (_needsMusic, _music, _open, _active) = (needsMusic, music, open, active);
        _source = music();
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>The music plays, but on another device, so nothing of it is heard here.</summary>
    public Func<bool> Elsewhere { private get; init; } = () => false;

    /// <summary>The music went to another device. What plays outside the comparison should come back.</summary>
    public Action? Left { private get; init; }

    /// <summary>Nobody uses it anymore.</summary>
    public Action? Closed { private get; init; }

    internal Func<TimeSpan>? ClockForTesting { get; set; }
    private TimeSpan Now => ClockForTesting?.Invoke() ?? _clock.Elapsed;

    /// <summary>What it shows changed.</summary>
    public event Action? Changed;

    /// <summary>The side that plays: true for A, null for none.</summary>
    public bool? Playing { get; private set; }

    /// <summary>It changes sides by itself.</summary>
    public bool Auto { get; private set; } = true;

    /// <summary>It waits for the music to go on.</summary>
    public bool Paused { get; private set; }

    /// <summary>The music plays on another device.</summary>
    public bool IsElsewhere => Elsewhere();

    /// <summary>The last side couldn't be played.</summary>
    public bool Failed { get; private set; }

    /// <summary>Both sides play the same four seconds. Otherwise the music just goes on.</summary>
    public bool SameSample => _passage is not null && !_live;

    /// <summary>It hasn't looked for a passage yet, but it will repeat one if it can.</summary>
    public bool WillRepeat => !_opened && !_live;

    /// <summary>The user can choose that: the player can jump back. With no music there's only the app's sample.</summary>
    public bool CanChooseSample => _passage is not null && _source is not null;

    /// <summary>How much of the four seconds has played, from 0 to 1.</summary>
    public double Progress => Playing is null ? 0 : Spent / Length;

    /// <summary>Both sides were heard enough in what plays now.</summary>
    public bool CanAnswer => _music() == _source && Heard(true) >= Least && Heard(false) >= Least;

    public TimeSpan Heard(bool a) => (a ? _heardA : _heardB) + (Playing == a && !_lost ? Spent - _from : TimeSpan.Zero);

    /// <summary>The user asked for the app's own sample, whatever plays.</summary>
    public bool SampleChosen { get; init; }

    /// <summary>With nothing playing, both sides play the app's own sample, which nobody asked for.</summary>
    public bool UsesSample => !SampleChosen && !_needsMusic && _music() is null;

    private TimeSpan Spent
    {
        get
        {
            var spent = Now - _since - _delay;
            return spent < TimeSpan.Zero ? TimeSpan.Zero : spent > Length ? Length : spent;
        }
    }

    /// <summary>A new round. Nothing plays until <see cref="Listen"/>.</summary>
    /// <param name="play">Plays A (true) or B. False if it couldn't.</param>
    public void Start(Func<bool, bool> play)
    {
        Silence();
        _lost = false;
        if (_music() != _source) Adopt(); // Nothing is playing it, so there's nothing to wait for.
        if (_opened) _passage?.Next();
        _play = play;
        _heardA = _heardB = TimeSpan.Zero;
        _resume = null;
        (Auto, Failed) = (true, false);
        Paused = _needsMusic && _music() is null;
        Changed?.Invoke();
    }

    /// <summary>
    /// The user chose a side. Once something plays, that also stops changing sides by itself. While the music is paused, the
    /// side starts when it goes on.
    /// </summary>
    public void Listen(bool a)
    {
        if (Playing is not null) Auto = false;
        Switch(a);
    }

    /// <summary>What is compared changed. The side that plays goes on with it, and both must be heard again before answering.</summary>
    /// <param name="side">The side to go on with, if another one plays. Changing sides by itself stays as it was.</param>
    public void Refresh(bool? side = null)
    {
        if (_play is null) return;
        var change = side is not null && Playing is not null && Playing != side;
        if (change) Silence();
        _heardA = _heardB = TimeSpan.Zero;
        if (change) Switch(side!.Value);
        else if (Playing is { } a)
        {
            _from = Spent;
            if (!_play(a)) (Playing, Failed, _waits) = (null, true, false);
        }
        Changed?.Invoke();
    }

    public void SetAuto(bool on)
    {
        Auto = on;
        if (on && Playing is null) Switch(true);
        else Changed?.Invoke();
    }

    public void SetSameSample(bool on)
    {
        if (!CanChooseSample || on == SameSample) return;
        _live = !on;
        if (Playing is { } a) Switch(a);
        else Changed?.Invoke();
    }

    /// <summary>The round ended. What plays outside the comparison is up to the caller.</summary>
    public void Stop()
    {
        Silence();
        (_play, _lost, _check, _resume) = (null, false, null, null);
        Close();
        _active(false);
    }

    /// <summary>Another song plays, or the music stopped or went on.</summary>
    public void MusicChanged()
    {
        if (_play is null)
        {
            if (_music() != _source) Adopt();
            return;
        }
        Watch();
        _check = Now + Settle;
        _timer.Start();
        Changed?.Invoke();
    }

    /// <summary>Stops counting as soon as something else plays, and goes on if it was only for a moment.</summary>
    private void Watch()
    {
        var lost = _music() != _source;
        if (lost == _lost) return;
        if (lost)
        {
            Bank();
            _check ??= Now + Settle;
        }
        else _from = Spent;
        _lost = lost;
        if (!lost && _waits && Playing is { } a) Switch(a);
    }

    internal void Tick()
    {
        if (_disposed || _play is null)
        {
            _timer.Stop();
            return;
        }
        Watch(); // Also if nobody said that the music changed.
        if (_check is { } at && Now >= at)
        {
            _check = null;
            if (CheckMusic()) return;
        }
        if (Playing is { } a)
        {
            if (!_lost && _passage is { Failed: true }) Broken(a);
            else if (!_lost && Spent >= Length) Switch(Auto ? !a : a);
            else Changed?.Invoke();
        }
        else if (_check is null) _timer.Stop();
    }

    /// <summary>True if it already changed what plays.</summary>
    private bool CheckMusic()
    {
        var music = _music();
        if (_needsMusic && music is null)
        {
            var away = IsElsewhere;
            if (Paused && (!away || _source is null)) return false;
            _resume = Playing ?? _resume;
            if (away)
            {
                // Nobody knows what was heard and what wasn't, not even if the same song comes back.
                Adopt();
                _active(false);
                Left?.Invoke();
            }
            else Silence(); // The same song can go on later from here.
            Paused = true;
            Changed?.Invoke();
            return true;
        }
        var resumed = Paused;
        Paused = false;
        var side = Playing ?? (resumed ? _resume : null);
        _resume = null;
        if (music != _source) Adopt();
        else if (!resumed) return false;
        if (side is { } a) Switch(a); // Changing sides by itself stays as it was.
        else Changed?.Invoke();
        return true;
    }

    /// <summary>What plays now is what is compared from here on: nothing that was heard or found before is about it.</summary>
    private void Adopt()
    {
        Close();
        (Playing, _waits, _lost, _from) = (null, false, false, TimeSpan.Zero);
        _heardA = _heardB = TimeSpan.Zero;
        _source = _music();
        _openFrom = _source is null ? null : Now + NewSong;
    }

    /// <summary>The passage stopped working while it played.</summary>
    private void Broken(bool a)
    {
        Close(keepLive: true);
        if (_source is null)
        {
            // Nobody knows since when there was nothing to hear.
            (Playing, _from, Failed) = (null, TimeSpan.Zero, true);
            if (a) _heardA = TimeSpan.Zero;
            else _heardB = TimeSpan.Zero;
        }
        Changed?.Invoke(); // A song just goes on.
    }

    private void Switch(bool a)
    {
        if (_play is null) return;
        if (Paused)
        {
            _resume = a;
            return;
        }
        _waits = false;
        // Nothing plays a side yet, so what changed can't be a jump, and there's nothing to wait for.
        if (Playing is null && _music() is var music && music != _source && !(_needsMusic && music is null)) Adopt();
        Watch();
        Silence();
        _active(true);
        if (_lost)
        {
            // The passage is from what played before. This side starts with whatever plays in a moment.
            Failed = !_play(a);
            if (!Failed) (Playing, _waits, _since, _delay) = (a, true, Now, TimeSpan.Zero);
            _timer.Start();
            Changed?.Invoke();
            return;
        }
        Open();
        Failed = !_play(a);
        if (!Failed && SameSample && !_passage!.Restart()) Close(keepLive: true);
        if (_opened && _passage is null && _source is null) Failed = true; // Without music, there's nothing to hear.
        if (!Failed)
        {
            (Playing, _since, _delay) = (a, Now, SameSample ? _passage!.Delay : TimeSpan.Zero);
            _timer.Start();
        }
        Changed?.Invoke();
    }

    private void Open()
    {
        if (_opened || (_openFrom is { } from && Now < from)) return;
        (_opened, _openFrom) = (true, null);
        _passage = _open(_source is not null);
        if (_source is null) _live = false;
    }

    /// <param name="keepLive">Don't look for another passage until the music changes.</param>
    private void Close(bool keepLive = false)
    {
        _passage?.Dispose();
        _passage = null;
        _opened = keepLive;
    }

    private void Silence()
    {
        Bank();
        (Playing, _from, _waits) = (null, TimeSpan.Zero, false);
    }

    /// <summary>Keeps what was heard of the side that plays.</summary>
    private void Bank()
    {
        if (_lost) return; // It was kept when it was lost.
        if (Playing == true) _heardA += Spent - _from;
        else if (Playing == false) _heardB += Spent - _from;
        _from = Spent;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
        _timer.Stop();
        Closed?.Invoke();
    }
}

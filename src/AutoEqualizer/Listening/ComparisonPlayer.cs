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
}

/// <summary>
/// Plays the two sides of a comparison: the same four seconds on both, one after the other by itself or when the user asks,
/// and it knows if each one was heard for long enough to answer. It has no screen and doesn't know what is compared. If the
/// player can't jump back, the music just goes on. For the UI thread.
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
    private string? _heardMusic; // What played when the passage was opened.
    private bool _opened, _live, _disposed;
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
        _timer.Tick += (_, _) => Tick();
    }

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

    /// <summary>The last side couldn't be played.</summary>
    public bool Failed { get; private set; }

    /// <summary>Both sides play the same four seconds. Otherwise the music just goes on.</summary>
    public bool SameSample => _passage is not null && !_live;

    /// <summary>It hasn't looked for a passage yet, but it will repeat one if it can.</summary>
    public bool WillRepeat => !_opened && !_live;

    /// <summary>The user can choose that: the player can jump back. With no music there's only the app's sample.</summary>
    public bool CanChooseSample => _passage is not null && _heardMusic is not null;

    /// <summary>How much of the four seconds has played, from 0 to 1.</summary>
    public double Progress => Playing is null ? 0 : Spent / Length;

    public bool CanAnswer => Heard(true) >= Least && Heard(false) >= Least;

    public TimeSpan Heard(bool a) => (a ? _heardA : _heardB) + (Playing == a ? Spent - _from : TimeSpan.Zero);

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
        if (_opened) _passage?.Next();
        _play = play;
        _heardA = _heardB = TimeSpan.Zero;
        (Auto, Failed) = (true, false);
        Paused = _needsMusic && _music() is null;
        Changed?.Invoke();
    }

    /// <summary>The user chose a side. Once something plays, that also stops changing sides by itself.</summary>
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
            if (!_play(a)) (Playing, Failed) = (null, true);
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
        _play = null;
        Close();
        _active(false);
    }

    /// <summary>Another song plays, or the music stopped or went on.</summary>
    public void MusicChanged()
    {
        if (_play is null) return;
        _check = Now + Settle;
        _timer.Start();
    }

    internal void Tick()
    {
        if (_disposed || _play is null)
        {
            _timer.Stop();
            return;
        }
        if (_check is { } at && Now >= at)
        {
            _check = null;
            if (CheckMusic()) return;
        }
        if (Playing is { } a)
        {
            if (Spent >= Length) Switch(Auto ? !a : a);
            else Changed?.Invoke();
        }
        else if (_check is null) _timer.Stop();
    }

    /// <summary>True if it already changed what plays.</summary>
    private bool CheckMusic()
    {
        var music = _music();
        if (_needsMusic && music is null != Paused)
        {
            Paused = !Paused;
            if (Paused) Silence();
            Changed?.Invoke();
            return true;
        }
        if (!_opened || music == _heardMusic) return false;
        Close();
        if (music is not null) _openFrom = Now + NewSong;
        if (Playing is not { } a) return false;
        Switch(a);
        return true;
    }

    private void Switch(bool a)
    {
        if (_play is null || Paused) return;
        Silence();
        _active(true);
        Open();
        Failed = !_play(a);
        if (!Failed && SameSample && !_passage!.Restart()) Close(keepLive: true);
        if (_opened && _passage is null && _heardMusic is null) Failed = true; // Without music, there's nothing to hear.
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
        (_opened, _openFrom, _heardMusic) = (true, null, _music());
        _passage = _open(_heardMusic is not null);
        if (_heardMusic is null) _live = false;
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
        if (Playing == true) _heardA += Spent - _from;
        else if (Playing == false) _heardB += Spent - _from;
        (Playing, _from) = (null, TimeSpan.Zero);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
        _timer.Stop();
    }
}

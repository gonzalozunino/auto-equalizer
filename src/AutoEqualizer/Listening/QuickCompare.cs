using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.Listening;

/// <summary>What the two sounds are called and what to say about the vote.</summary>
internal sealed record QuickWords(string Original, string Change, string PickedOriginal, string PickedChange)
{
    public static readonly QuickWords Default = new("Before", "After",
        "You picked the sound you had. Lower the intensity, or leave it as it was.", "You picked the new sound.");
}

/// <summary>
/// Before and after a change the user is about to use. The names are in view, so there's no vote: using it is the decision.
/// With Blind mode, one vote and then it tells which was which. The vote isn't saved here: see <see cref="Picked"/>.
/// </summary>
internal sealed class QuickCompare : IDisposable
{
    private readonly ComparisonView _view;
    private readonly ComparisonPlayer _player;
    private readonly Func<bool, bool> _play;
    private readonly Action _end;
    private readonly QuickWords _words;
    private BlindRound? _round; // Null while the names are in view.
    private BlindAnswer? _picked;
    private bool _blind, _on, _sounds, _paused;
    private bool? _side; // What plays, or what will once the music goes on.

    /// <param name="play">Plays the change (true) or what was there. False if it couldn't.</param>
    /// <param name="end">Goes back to what plays outside the comparison.</param>
    public QuickCompare(ComparisonView view, ComparisonPlayer player, Func<bool, bool> play, Action end, QuickWords? words = null)
    {
        (_view, _player, _play, _end, _words) = (view, player, play, end, words ?? QuickWords.Default);
        view.Hint = Hint;
        view.Voted += OnVoted;
        view.BlindChanged += SetBlind;
        view.Again += () => Begin();
        player.Changed += OnChanged;
        view.Use(player);
        Show();
    }

    /// <summary>Which letter has the change in the next rounds. For tests.</summary>
    internal Func<bool>? ChangeIsAForTesting { get; set; }
    internal ComparisonPlayer Player => _player;

    /// <summary>The answer or the names changed.</summary>
    public event Action? Changed;

    /// <summary>The vote of this round, or null.</summary>
    public BlindAnswer? Picked => _picked;

    /// <summary>The names are in view, or the user picked the change without them.</summary>
    public bool Favors => !_blind || _picked == BlindAnswer.Change;

    /// <summary>Something new to compare. It starts by itself if music plays, with the change first.</summary>
    public void Begin()
    {
        var listen = !_player.UsesSample || _player.Playing is not null; // Nobody expects a sound out of the silence.
        _on = true;
        _picked = null;
        _round = !_blind ? null : ChangeIsAForTesting is { } isA ? new BlindRound(isA()) : new BlindRound(Random.Shared);
        if (!listen)
        {
            Rest();
            return;
        }
        _side = _blind;
        _paused = false;
        _player.Start(Play);
        _player.Listen(_side.Value);
        Show();
    }

    /// <summary>The user changed how strong it is.</summary>
    /// <param name="hear">Play the change if it's known that the other one plays, so the user hears what they are doing.</param>
    public void Adjust(bool hear = false)
    {
        if (!_on) return;
        // The letters are known by now.
        if (_picked is not null || _player.Playing is null) Begin();
        else if (hear && !_blind) _player.Refresh(false);
        else _player.Refresh();
    }

    /// <summary>What is under the change is different now.</summary>
    public void Refresh()
    {
        if (_on) _player.Refresh();
    }

    /// <summary>Leaves what plays outside the comparison until the user presses a side.</summary>
    public void Rest()
    {
        if (!_on) return;
        Silence(restore: true);
        _player.Start(Play);
        Show();
    }

    /// <summary>There's nothing to compare anymore.</summary>
    /// <param name="restore">False if something else is about to play.</param>
    public void End(bool restore = true)
    {
        if (!_on) return;
        _on = false;
        Silence(restore);
    }

    /// <summary>Silent until <see cref="Rest"/> or <see cref="Begin"/>.</summary>
    public void Hold() => Silence(restore: true);

    public void MusicChanged()
    {
        if (!_on) return;
        _player.MusicChanged();
        _view.Draw();
    }

    private void Silence(bool restore)
    {
        _side = null;
        _paused = false;
        _player.Stop();
        if (_sounds && restore) _end();
        _sounds = false;
    }

    private bool Play(bool a)
    {
        _sounds = true;
        return _play(HasChange(a));
    }

    /// <summary>With the names in view, the change is on the right.</summary>
    private bool HasChange(bool a) => _round?.HasChange(a) ?? !a;

    private void OnChanged()
    {
        if (_player.Playing is { } playing) _side = playing;
        if (_player.Paused)
        {
            _paused = true;
            return;
        }
        if (!_paused) return;
        _paused = false;
        if (_side is { } side) _player.Listen(side); // It goes on with the music.
    }

    private void SetBlind(bool on)
    {
        if (_blind == on) return;
        _blind = on;
        if (_on) Begin();
        else Show();
    }

    private void OnVoted(bool? a)
    {
        if (_round is null || _picked is not null) return;
        _picked = _round.Answer(a);
        Rest();
        _view.SideA.Focus();
    }

    private void Show()
    {
        string Name(bool a) => HasChange(a) ? _words.Change : _words.Original;
        _view.Names = !_blind ? (Name(true), Name(false)) : _picked is null ? null : ($"A · {Name(true)}", $"B · {Name(false)}");
        _view.Voting = _blind && _picked is null;
        _view.Known = _picked is not null;
        _view.ShowBlind(_blind);
        _view.ShowResult(_picked switch
        {
            null => null,
            BlindAnswer.Change => _words.PickedChange,
            BlindAnswer.Original => _words.PickedOriginal,
            _ => "You couldn’t tell them apart. Either one is fine for you.",
        });
        _view.Draw();
        Changed?.Invoke();
    }

    private string Hint() =>
        _player.UsesSample && _player.Playing is null ? "No music is playing. Press one to hear it on a short sample."
        : !_view.Voting ? ""
        : _player.CanAnswer ? "One answer is enough. Then you’ll see which one is which."
        : "Listen to each one for at least two seconds to answer.";

    public void Dispose() => _player.Dispose();
}

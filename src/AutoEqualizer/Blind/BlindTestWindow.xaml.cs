using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Listening;
using AutoEqualizer.Services;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.Blind;

/// <summary>
/// The screen of a blind test: the preset eased for a song, one round for each song, or the correction of the user's
/// headphones, with any song. <see cref="ComparisonPlayer"/> plays it and the rules decide when it ends. The score isn't shown.
/// </summary>
public partial class BlindTestWindow
{
    /// <summary>Room around the window for its shadow.</summary>
    private const double Edge = 24;
    private const int MostSongs = 3;

    private static readonly Brush Quiet = Frozen(0xB4, 0xB4, 0xC0), Full = Frozen(0x8C, 0x8C, 0xFF), Line = Frozen(0x3A, 0x39, 0x45), Hollow = Frozen(0x77, 0x75, 0x8A);

    private readonly AppState _state;
    private readonly AutoEqController _controller;
    private readonly HeadphoneSetting? _headphones;
    private readonly ComparisonPlayer _player;
    private BlindRound? _round;
    private string? _song; // Of the round.
    private string? _problem;
    private BlindAnswer? _justSaved;
    private string _savedFor = "";
    private bool _answering, _syncing, _closed;

    /// <param name="headphones">The correction to test, or null to test easing the preset.</param>
    public BlindTestWindow(AppState state, AutoEqController controller, HeadphoneSetting? headphones = null)
    {
        (_state, _controller, _headphones) = (state, controller, headphones);
        _player = controller.Compare(needsMusic: headphones is null);
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height + 2 * Edge;
        Body.SizeChanged += (_, e) => Body.Clip = new RectangleGeometry(new Rect(e.NewSize), Frame.CornerRadius.TopLeft, Frame.CornerRadius.TopLeft);
        SizeChanged += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            if (Top + ActualHeight - Edge > area.Bottom) Top = Math.Max(area.Top, area.Bottom - ActualHeight + 2 * Edge) - Edge;
        };
        Loaded += (_, _) =>
        {
            if (!TestsHeadphones) _controller.SetTestingEasing(true);
            _state.PropertyChanged += OnStateChanged;
            _player.Changed += ShowRound;
            Refresh(play: true);
        };
    }

    /// <summary>Which letter has the change in the next rounds. For tests.</summary>
    internal Func<bool>? ChangeIsAForTesting { get; set; }
    internal ComparisonPlayer Player => _player;

    private bool TestsHeadphones => _headphones is not null;
    private string Playing => $"{_state.TrackTitle}\n{_state.Artist}";
    private BlindTest Test => _headphones is { } setting ? _controller.HeadphoneTest(setting) : _state.EasingTest;

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.TrackTitle) or nameof(AppState.HasTrack) or nameof(AppState.IsPlaying)) _player.MusicChanged();
        if (e.PropertyName is nameof(AppState.TrackTitle) or nameof(AppState.HasTrack) or nameof(AppState.Fit)
            or nameof(AppState.Genre) or nameof(AppState.ActiveCustom) or nameof(AppState.AutoMode) or nameof(AppState.ListenToSongs)) Refresh(play: false);
    }

    // ---------- What to show ----------

    /// <param name="play">The user just asked to compare. A song that starts by itself isn't repeated until they press A or B.</param>
    private void Refresh(bool play)
    {
        if (_closed || _answering) return;
        var test = Test;
        var song = TestsHeadphones ? "" : _controller.EasingRound;
        if (test.IsOver || song is null)
        {
            if (_round is not null) EndRound();
        }
        else if (_round is null || song != _song)
        {
            if (_round is not null) EndRound();
            _song = song;
            (_justSaved, _problem) = (null, null);
            _round = ChangeIsAForTesting is { } isA ? new BlindRound(isA()) : new BlindRound(Random.Shared);
            _player.Start(Play);
            if (play) _player.Listen(true);
        }
        if (_savedFor != Playing) _justSaved = null; // It was about another song.
        RoundPanel.Visibility = Visible(_round is not null);
        WaitPanel.Visibility = Visible(_round is null && !test.IsOver);
        ResultPanel.Visibility = Visible(test.IsOver);
        if (_round is not null) ShowRound();
        else if (test.IsOver) ShowResult(test);
        else ShowWait(test);
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private bool Play(bool a)
    {
        var changed = _round!.HasChange(a);
        return _headphones is { } setting ? _controller.PlayHeadphoneRound(setting, changed) : _controller.PlayEasingRound(changed);
    }

    /// <summary>Back to what plays outside the test.</summary>
    private void EndRound()
    {
        (_round, _song) = (null, null);
        _player.Stop();
        _controller.EndSuggestion();
    }

    // ---------- A round ----------

    private void ShowRound()
    {
        if (_round is null) return;
        var test = Test;
        Subject.Text = _headphones is { } setting ? $"Correction for {setting.Correction.Name}{(_state is { HasTrack: true, IsPlaying: true } ? $" · {_state.TrackTitle}" : "")}"
            : $"{_state.TrackTitle} · {_state.Artist}";
        ShowDots(Dots, test.Done + 1);
        SetText(Counter, $"{(TestsHeadphones ? "Round" : "Song")} {test.Done + 1} · We’ll stop when your preference is clear.");
        SetText(About, _player.SameSample ? "Same sample · Matched loudness" : "Matched loudness");
        SideA.IsEnabled = SideB.IsEnabled = AutoToggle.IsEnabled = !_player.Paused;
        SampleToggle.IsEnabled = !_player.Paused && _player.CanChooseSample;
        ShowSide(SideA, WordA, true);
        ShowSide(SideB, WordB, false);
        Bar.ScaleX = _player.Progress;
        SetText(Time, $"0:{Math.Floor(_player.Progress * ComparisonPlayer.Length.TotalSeconds):00} / 0:{ComparisonPlayer.Length.TotalSeconds:00}");
        _syncing = true;
        AutoToggle.IsChecked = _player.Auto;
        SampleToggle.IsChecked = _player.SameSample;
        _syncing = false;
        BetterA.IsEnabled = Same.IsEnabled = BetterB.IsEnabled = _player.CanAnswer;
        SetText(Tip, _problem ?? (_player.Failed ? "Couldn’t play it. Check the output in Settings."
            : _player.Paused ? "The music is paused. Play it to listen."
            : !_player.CanAnswer ? "Listen to each one for at least two seconds to answer."
            : "If you can’t tell, say so. You’ll see the result at the end."));
    }

    private void ShowSide(Button button, TextBlock word, bool a)
    {
        var playing = _player.Playing == a;
        button.Tag = playing ? "On" : null;
        SetText(word, playing ? "Playing" : _player.Heard(a) > TimeSpan.Zero ? "Listen again" : "Listen");
        AutomationProperties.SetItemStatus(button, playing ? "Playing" : "");
    }

    /// <summary>Six rounds decide, or up to ten if they don't.</summary>
    private static void ShowDots(System.Windows.Controls.Panel dots, int filled)
    {
        var count = filled > BlindRules.Sure ? BlindRules.Longest : BlindRules.Sure;
        if (dots.Tag is (int f, int c) && f == filled && c == count) return;
        dots.Tag = (filled, count);
        dots.Children.Clear();
        for (var i = 0; i < count; i++)
            dots.Children.Add(new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 8, 0),
                Background = i < filled ? Full : null, BorderBrush = i < filled ? Full : Hollow, BorderThickness = new Thickness(1.5),
            });
    }

    /// <summary>The same text again would be read out again.</summary>
    private static void SetText(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }

    private void OnA(object sender, RoutedEventArgs e) => _player.Listen(true);
    private void OnB(object sender, RoutedEventArgs e) => _player.Listen(false);

    private void OnAuto(object sender, RoutedEventArgs e)
    {
        if (!_syncing) _player.SetAuto(AutoToggle.IsChecked == true);
    }

    private void OnSample(object sender, RoutedEventArgs e)
    {
        if (!_syncing) _player.SetSameSample(SampleToggle.IsChecked == true);
    }

    private void OnBetterA(object sender, RoutedEventArgs e) => Answer(true);
    private void OnBetterB(object sender, RoutedEventArgs e) => Answer(false);
    private void OnSame(object sender, RoutedEventArgs e) => Answer(null);

    private void Answer(bool? a)
    {
        if (_round is null || !_player.CanAnswer) return;
        var answer = _round.Answer(a);
        _answering = true; // The answer changes what the song has, and that isn't another round.
        bool saved;
        try { saved = _headphones is { } setting ? _controller.AnswerHeadphoneRound(setting, answer) : _controller.AnswerEasingRound(answer); }
        finally { _answering = false; }
        if (!saved)
        {
            _problem = "Couldn’t save your answer. Try again.";
            ShowRound();
            return;
        }
        // The headphones go on with the next passage of the same music.
        if (TestsHeadphones && !Test.IsOver) _round = null;
        else EndRound();
        Refresh(play: true);
        (_justSaved, _savedFor) = (answer, Playing);
        if (_round is not null) SideA.Focus();
        else if (Test.IsOver) FirstButton.Focus();
        else ShowWait(Test);
    }

    // ---------- Between songs ----------

    private void ShowWait(BlindTest test)
    {
        SetText(WaitTitle, _justSaved is not null ? "Saved" : test.Done == 0 ? "Play a song to start" : "Play another song to go on");
        ShowDots(WaitDots, test.Done);
        WaitCounter.Text = $"{(test.Done > 0 ? $"{test.Done} {(test.Done == 1 ? "song" : "songs")} done · " : "")}We’ll stop when your preference is clear.";
        var kept = _justSaved switch
        {
            null => "",
            BlindAnswer.CantTell => "The preset stays as it is for this song. ",
            _ => "What you picked stays on for this song. ",
        };
        WaitText.Text = kept + (!_state.ListenToSongs ? "Turn on Listen to your music in Settings to go on: the test needs to know what each song has."
            : !_state.AutoMode && (_state.ActiveCustom is not null || _state.Genre != _state.DetectedGenre)
                ? "Auto by genre is off. Turn it on, so each song plays with its own preset."
            : _justSaved is not null ? "The next round starts when you play another song that has something to compare."
            : "A round starts by itself when a song already has plenty of something that its preset adds. For a new song, that takes about a minute.");
        Songs.Children.Clear();
        foreach (var song in _controller.SongsToCompare(MostSongs))
        {
            var row = new DockPanel { Height = 42 };
            var artist = new TextBlock { Text = song.Artist, FontSize = 14, Foreground = Quiet, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
            DockPanel.SetDock(artist, Dock.Right);
            row.Children.Add(artist);
            row.Children.Add(new TextBlock { Text = song.Title, FontSize = 14.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            Songs.Children.Add(new Border { Child = row, BorderBrush = Line, BorderThickness = new Thickness(0, Songs.Children.Count > 0 ? 1 : 0, 0, 0) });
        }
        Suggested.Visibility = Visible(Songs.Children.Count > 0);
    }

    // ---------- The result ----------

    private bool InUse => _headphones is { } setting && _state.Headphones is { Filters: not null } used && used.Correction.Id == setting.Correction.Id;

    /// <summary>What the first button does besides closing, or null.</summary>
    private (string Do, string Dont, Func<bool> Run)? Recommendation(BlindTest test) => (test.Verdict, _headphones) switch
    {
        (Verdict.Change, null) when !_state.EaseAutomatically => ("Make it automatic", "Keep asking me", () => _state.EaseAutomatically = true),
        (Verdict.Change, { } setting) when !InUse => ("Use correction", "Not now", () => _controller.SetHeadphones(setting)),
        (Verdict.Original, { } setting) when InUse => ("Turn it off", "Keep it on", () => _controller.SetHeadphones(setting with { Enabled = false })),
        _ => null,
    };

    private void ShowResult(BlindTest test)
    {
        var (change, original, times) = TestsHeadphones ? ("the correction", "the original sound", "times") : ("the eased sound", "the presets as they are", "songs");
        string Picked(int votes) => $"You picked {(test.Passed ? change : original)} {(TestsHeadphones ? "" : "on ")}{votes} of {test.Done} {times}. "
            + $"Guessing gets a result like this about 1 time in {test.Rules.OneIn}.";
        (ResultTitle.Text, Odds.Text) = test.Verdict switch
        {
            Verdict.Change => ($"You prefer {change}", Picked(test.Won)),
            Verdict.Original => ($"You prefer {original}", Picked(test.Lost)),
            Verdict.NoDifference => ("You can’t hear a clear difference", $"You couldn’t tell them apart {(BlindRules.Alike == 3 ? "three" : BlindRules.Alike)} times in a row."),
            _ => ("No clear preference", "Your answers were too mixed for more rounds to settle it."),
        };
        Means.Text = (test.Verdict, TestsHeadphones) switch
        {
            (Verdict.Change, false) => $"AutoEqualizer can {(_state.EaseAutomatically ? "go on easing" : "now ease")} the preset by itself when a song already has plenty. It takes back {GenreRange.MaxCut:0} dB at most, tells you every time, and you can undo it.",
            (Verdict.Original, false) => "It will keep asking before it eases a song. You can turn that off in Settings.",
            (_, false) => "Nothing changes: it will keep asking before it eases a song.",
            (Verdict.Change, _) => InUse ? "It’s already on for these headphones." : "We recommend using it with these headphones.",
            (Verdict.Original, _) => InUse ? "We recommend turning the correction off." : "We recommend leaving the correction off.",
            _ => "Nothing changes: your current settings stay.",
        };
        (FirstButton.Content, SecondButton.Content) = Recommendation(test) is { } r ? (r.Do, r.Dont) : ("Done", "Test again");
    }

    private void OnFirst(object sender, RoutedEventArgs e)
    {
        if (Recommendation(Test) is { } recommendation && !recommendation.Run())
        {
            Means.Text = _state.Status;
            return;
        }
        Close();
    }

    private void OnSecond(object sender, RoutedEventArgs e)
    {
        if (Recommendation(Test) is not null)
        {
            Close();
            return;
        }
        if (!(_headphones is { } setting ? _controller.RestartHeadphoneTest(setting) : _controller.RestartEasingTest()))
        {
            Means.Text = "Couldn’t start another test. Try again.";
            return;
        }
        _justSaved = null;
        Refresh(play: true);
    }

    // ---------- The window ----------

    private void OnDrag(object sender, MouseButtonEventArgs e) => DragMove();
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _state.PropertyChanged -= OnStateChanged;
        _player.Changed -= ShowRound;
        _player.Dispose();
        _controller.EndSuggestion();
        if (!TestsHeadphones) _controller.SetTestingEasing(false);
        base.OnClosed(e);
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

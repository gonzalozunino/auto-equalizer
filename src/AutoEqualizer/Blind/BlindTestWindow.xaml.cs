using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Services;
using Button = System.Windows.Controls.Button;

namespace AutoEqualizer.Blind;

/// <summary>
/// The user compares two sounds without knowing which one has the change: the preset eased for a song, one round for each
/// song, or the correction of their headphones, with any song. The score is shown only at the end.
/// </summary>
public partial class BlindTestWindow
{
    /// <summary>Room around the window for its shadow.</summary>
    private const double Edge = 24;
    private const int MostSongs = 3;

    private static readonly Brush Quiet = Frozen(0xB4, 0xB4, 0xC0), Won = Frozen(0x8C, 0x8C, 0xFF), Line = Frozen(0x3A, 0x39, 0x45), Hollow = Frozen(0x77, 0x75, 0x8A);

    private readonly AppState _state;
    private readonly AutoEqController _controller;
    private readonly HeadphoneSetting? _headphones;
    private BlindRound? _round;
    private string? _song; // Of the round.
    private bool? _playingA;
    private BlindAnswer? _justSaved;
    private string _savedFor = "";
    private bool _answering, _closed;

    /// <param name="headphones">The correction to test, or null to test easing the preset.</param>
    public BlindTestWindow(AppState state, AutoEqController controller, HeadphoneSetting? headphones = null)
    {
        (_state, _controller, _headphones) = (state, controller, headphones);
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
            Refresh();
        };
    }

    /// <summary>Which letter has the change in the next rounds. For tests.</summary>
    internal Func<bool>? ChangeIsAForTesting { get; set; }

    private bool TestsHeadphones => _headphones is not null;
    private string Playing => $"{_state.TrackTitle}\n{_state.Artist}";
    private BlindTest Test => _headphones is { } setting ? _controller.HeadphoneTest(setting) : _state.EasingTest;

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.TrackTitle) or nameof(AppState.HasTrack) or nameof(AppState.IsPlaying) or nameof(AppState.Fit)
            or nameof(AppState.Genre) or nameof(AppState.ActiveCustom) or nameof(AppState.AutoMode) or nameof(AppState.ListenToSongs)) Refresh();
    }

    // ---------- What to show ----------

    private void Refresh()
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
            EndRound();
            _song = song;
            _justSaved = null;
            _round = ChangeIsAForTesting is { } isA ? new BlindRound(isA()) : new BlindRound(Random.Shared);
        }
        // Another song may have another preset under both sounds.
        else if (TestsHeadphones && _playingA is { } a) Play(a);
        if (_savedFor != Playing) _justSaved = null; // It was about another song.
        RoundPanel.Visibility = Visible(_round is not null);
        WaitPanel.Visibility = Visible(_round is null && !test.IsOver);
        ResultPanel.Visibility = Visible(test.IsOver);
        if (_round is not null) ShowRound(test);
        else if (test.IsOver) ShowResult(test);
        else ShowWait(test);
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Back to what plays outside the test.</summary>
    private void EndRound()
    {
        (_round, _song, _playingA) = (null, null, null);
        _controller.EndSuggestion();
    }

    // ---------- A round ----------

    private void ShowRound(BlindTest test, string? problem = null)
    {
        var name = _state.HasTrack ? $"{_state.TrackTitle} · {_state.Artist}" : "";
        Subject.Text = _headphones is not { } setting ? name
            : $"Correction for {setting.Correction.Name}{(_state.HasTrack ? $" · {_state.TrackTitle}" : "")}";
        SetText(Counter, $"{(TestsHeadphones ? "Round" : "Song")} {test.Done + 1} of {BlindTest.Rounds}");
        About.Text = TestsHeadphones
            ? "One has the correction and the other doesn’t, in random order. Both play at the same loudness."
            : "One is the preset as it is and the other is eased for this song, in random order. Both play at the same loudness.";
        var paused = _state is { HasTrack: true, IsPlaying: false };
        SideA.IsEnabled = SideB.IsEnabled = !paused;
        ShowSide(SideA, WordA, true);
        ShowSide(SideB, WordB, false);
        BetterA.IsEnabled = Same.IsEnabled = BetterB.IsEnabled = _round!.CanAnswer;
        SetText(Tip, problem ?? (paused ? "The music is paused. Play it to listen."
            : !_round.CanAnswer ? "Listen to both to answer."
            : $"If you can’t tell, say so: it counts as no difference. You’ll see the result after round {BlindTest.Rounds}."));
    }

    private void ShowSide(Button button, TextBlock word, bool a)
    {
        var playing = _playingA == a;
        button.Tag = playing ? "On" : null;
        word.Text = playing ? "Playing" : _round!.Heard(a) ? "Listen again" : "Listen";
        AutomationProperties.SetItemStatus(button, playing ? "Playing" : "");
    }

    /// <summary>The same text again would be read out again.</summary>
    private static void SetText(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }

    private void OnA(object sender, RoutedEventArgs e) => Listen(true);
    private void OnB(object sender, RoutedEventArgs e) => Listen(false);

    private void Listen(bool a)
    {
        if (_round is null) return;
        var played = Play(a);
        ShowRound(Test, played ? null : "Couldn’t play it. Check the output in Settings.");
    }

    private bool Play(bool a)
    {
        // It counts as heard only if it plays.
        var changed = _round!.HasChange(a);
        if (!(_headphones is { } setting ? _controller.PlayHeadphoneRound(setting, changed) : _controller.PlayEasingRound(changed))) return false;
        _round.Listen(a);
        _playingA = a;
        return true;
    }

    private void OnBetterA(object sender, RoutedEventArgs e) => Answer(true);
    private void OnBetterB(object sender, RoutedEventArgs e) => Answer(false);
    private void OnSame(object sender, RoutedEventArgs e) => Answer(null);

    private void Answer(bool? a)
    {
        if (_round is not { CanAnswer: true }) return;
        var answer = _round.Answer(a);
        _answering = true; // The answer changes what the song has, and that isn't another round.
        bool saved;
        try { saved = _headphones is { } setting ? _controller.AnswerHeadphoneRound(setting, answer) : _controller.AnswerEasingRound(answer); }
        finally { _answering = false; }
        if (!saved)
        {
            ShowRound(Test, "Couldn’t save your answer. Try again.");
            return;
        }
        EndRound();
        (_justSaved, _savedFor) = (answer, Playing);
        Refresh();
        if (_round is not null) SideA.Focus();
        else if (Test.IsOver) FirstButton.Focus();
    }

    // ---------- Between songs ----------

    private void ShowWait(BlindTest test)
    {
        SetText(WaitTitle, _justSaved is not null ? $"Saved, {test.Done} of {BlindTest.Rounds}"
            : test.Done == 0 ? "Play a song to start" : $"{test.Done} of {BlindTest.Rounds} songs done");
        DonePart.Width = new GridLength(test.Done, GridUnitType.Star);
        LeftPart.Width = new GridLength(BlindTest.Rounds - test.Done, GridUnitType.Star);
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

    private bool OffersAutomatic(BlindTest test) => !TestsHeadphones && test.Passed && !_state.EaseAutomatically;

    private void ShowResult(BlindTest test)
    {
        var (change, original) = TestsHeadphones ? ("correction", "sound without it") : ("eased sound", "preset as it is");
        var lost = test.Lost >= BlindTest.Needed;
        ResultTitle.Text = test.Passed ? $"The {change} won {test.Won} of {BlindTest.Rounds}"
            : lost ? $"The {original} won {test.Lost} of {BlindTest.Rounds}" : $"No clear winner: {test.Won} of {BlindTest.Rounds}";
        Marks.Children.Clear();
        foreach (var answer in test.Answers)
        {
            var won = answer == BlindAnswer.Change;
            Marks.Children.Add(new Border
            {
                Height = 28, CornerRadius = new CornerRadius(5), Margin = new Thickness(3, 0, 3, 0),
                Background = won ? Won : null, BorderBrush = won ? Won : Hollow, BorderThickness = new Thickness(1.5),
            });
        }
        WonText.Text = $"{(TestsHeadphones ? "Corrected" : "Eased")} was better, {test.Won}";
        LostText.Text = $"{(TestsHeadphones ? "Without it" : "Preset")} was better or no difference, {BlindTest.Rounds - test.Won}";
        var side = test.Passed ? test.Won : test.Lost;
        Odds.Text = test.Passed || lost ? $"Guessing gets {side} or more only about 1 time in {BlindTest.OneIn(side):N0}."
            : $"It needs {BlindTest.Needed}, because guessing gets that far only about 1 time in {BlindTest.OneIn(BlindTest.Needed)}.";
        Means.Text = TestsHeadphones
            ? test.Passed ? "You prefer these headphones with the correction." : lost ? "You prefer these headphones without the correction."
                : "You may not notice much with the correction. Keep it or not, as you like."
            : test.Passed ? $"AutoEqualizer can {(_state.EaseAutomatically ? "go on easing" : "now ease")} the preset by itself when a song already has plenty. It takes back {GenreRange.MaxCut:0} dB at most, tells you every time, and you can undo it."
                : "It will keep asking before it eases a song. You can start another test with new songs.";
        (FirstButton.Content, SecondButton.Content) = OffersAutomatic(test) ? ("Make it automatic", "Keep asking me") : ("Done", "Test again");
    }

    private void OnFirst(object sender, RoutedEventArgs e)
    {
        if (OffersAutomatic(Test)) _state.EaseAutomatically = true;
        Close();
    }

    private void OnSecond(object sender, RoutedEventArgs e)
    {
        if (OffersAutomatic(Test))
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
        Refresh();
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

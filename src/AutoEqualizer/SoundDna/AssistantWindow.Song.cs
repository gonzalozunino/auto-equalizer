using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna;

/// <summary>The answers about the playing song: what makes it sound that way, and a change for that song only.</summary>
public partial class AssistantWindow
{
    private SongAnswer? _answer;
    private string _asked = "";
    private int _level;
    private bool _plain;  // The user asked for a change that the song doesn't need.
    private IReadOnlyList<PeqFilter>? _used; // In use for this song and this end of the sound.
    private string _keptText = "";

    /// <summary>The user wants to calibrate the speaker instead.</summary>
    public bool OpenMySound { get; private set; }

    /// <summary>The tests don't touch the real clipboard.</summary>
    internal Action<string> SetClipboard { private get; set; } = text => Clipboard.SetDataObject(text, copy: true);

    private bool ShowsFix => _answer?.Report is { } report && (report.Explains || _answer.Kept || _plain);

    private IReadOnlyList<(SongCut Cut, PeqFilter Filter)> Changes => _answer!.Report!.Filters(_level, SongStrength.Value / 100);
    private IReadOnlyList<PeqFilter> Filters => [.. Changes.Select(c => c.Filter)];

    /// <summary>What is on screen is what is in use. Moving it makes it something new to keep, and moving it back doesn't.</summary>
    private bool Kept => _used is not null && _used.SequenceEqual(Filters);

    // ---------- Asking ----------

    private void StartSong()
    {
        if (_host.Song is not { } song) return;
        song.Changed += OnSongChanged;
        Closed += (_, _) => song.Changed -= OnSongChanged;
        TuneButton.Visibility = Shown(song.CanTune);
        ShowQuestions();
    }

    private void ShowQuestions()
    {
        var track = _host.Song?.Track();
        Questions.Visibility = Shown(track is not null);
        QuestionsTitle.Text = $"Ask about {track}";
    }

    private void OnQuestion(object sender, RoutedEventArgs e)
    {
        StopListening(discard: true);
        Ask(ReferenceEquals(sender, BoomyButton) ? SongTopic.Boomy : SongTopic.Harsh,
            ReferenceEquals(sender, BoomyButton) ? "Why does this sound boomy?" : "Why does this sound harsh?");
    }

    /// <summary>True if the words were about the song or the answer on screen, and this took care of them.</summary>
    private bool AnswersSong(string phrase)
    {
        if (_host.Song is null) return false;
        if (SongQuestion.Parse(phrase) is { } topic)
        {
            Ask(topic, phrase);
            return true;
        }
        if (_answer?.Report is not { } report) return false;
        var followUp = SongQuestion.ParseFollowUp(report.Topic, phrase);
        if (followUp == FollowUp.None) return false;
        if (followUp == FollowUp.Unclear || !ShowsFix && followUp == FollowUp.Weaker)
        {
            // "More bass" for a song that doesn't need less is an ordinary request.
            if (followUp == FollowUp.Weaker) return false;
            ShowMessage($"I’m not sure which way to go. Say it like “{LessWords}” or “{MoreWords}”.");
            return true;
        }
        if (!ShowsFix)
        {
            TryLess(phrase);
            return true;
        }
        var level = _level + (followUp == FollowUp.Stronger ? 1 : -1);
        if (Math.Abs(level) > SongReport.MaxLevel)
        {
            ShowMessage(level > 0 ? "That’s the most it takes off a song. If every song sounds this way, tune it with My Sound."
                : _used is null ? "That’s the least it takes off. To keep the song as it was, close this without using it."
                : "That’s the least it takes off.");
            return true;
        }
        _level = level;
        _asked = phrase;
        SetWords("");
        ShowAnswer(SongReport.Moved(report.Topic, followUp == FollowUp.Stronger));
        return true;
    }

    private string LessWords => _answer!.Topic switch { SongTopic.Boomy => "a bit less bass", SongTopic.Muddy => "a bit less mud", _ => "a bit less treble" };
    private string MoreWords => _answer!.Topic switch { SongTopic.Boomy => "bring some bass back", SongTopic.Muddy => "bring some body back", _ => "bring some detail back" };

    private void Ask(SongTopic topic, string words)
    {
        _asked = words;
        _suggestion = null;
        Curve.OutputGains = null;
        SetWords("");
        _preview.Cancel();
        Refresh(_host.Song!.Ask(topic));
    }

    private void Refresh(SongAnswer answer)
    {
        _answer = answer;
        (_level, _plain, _used) = (0, false, null);
        _keptText = KeptText(answer.Remembered);
        SongStrength.Value = 100;
        if (answer.Kept) _used = Filters;
        FiltersPanel.Visibility = Visibility.Collapsed;
        if (answer.Report is { } report) ShowAnswer(report.Headline);
        else ShowWaiting(answer);
    }

    private void OnSongChanged()
    {
        if (_closed) return;
        ShowQuestions();
        if (_answer is not { } answer) return;
        var track = _host.Song!.Track();
        if (answer.Kind == SongAnswerKind.Ready ? _host.Song.IsCurrent(answer) : answer.Track == track)
        {
            // It answers by itself once it has heard enough.
            if (answer.Kind != SongAnswerKind.Ready) Refresh(_host.Song.Ask(answer.Topic));
            return;
        }
        if (answer.Kind == SongAnswerKind.NoSong)
        {
            if (track is not null) Refresh(_host.Song.Ask(answer.Topic));
            return;
        }
        Clear();
        ShowMessage(answer.Track == track ? "The preset changed, so that answer is out of date. Ask again."
            : track is null ? "The song ended. Play one and ask again." : $"The song changed. Ask again about {track}.");
    }

    // ---------- Without an answer yet ----------

    private void ShowWaiting(SongAnswer answer)
    {
        Show(Waiting);
        EndCompare();
        var songs = answer.Songs is { } genre ? $"other {genre} songs" : "other songs";
        var (title, text) = answer.Kind switch
        {
            SongAnswerKind.NoSong => ("Nothing is playing", "Play a song and the answer appears here by itself."),
            SongAnswerKind.Spoken => ("This isn’t music", "I can only compare songs. You can still ask for a change, like “clearer vocals”."),
            SongAnswerKind.Off => ("To answer that, AutoEqualizer has to hear the song",
                "It listens to your music app only, on this PC. Nothing is recorded or sent, and it doesn’t use the microphone. In a browser, it hears the other tabs too."),
            SongAnswerKind.CantHear => ("I can’t hear this song",
                "It may be playing on another device or muted in the app. You can still ask for a change, like “less bass”."),
            SongAnswerKind.Paused => ("The music is paused",
                $"It takes about a minute of music to compare it with {songs}. Press play and the answer appears here by itself."),
            _ => ("Still listening to this song",
                $"It takes about a minute of music to compare it with {songs}. The answer appears here by itself. You can also ask for a change now, like “less bass”."),
        };
        WaitingAsked.Text = Quoted;
        if (WaitingTitle.Text != title) WaitingTitle.Text = title; // The same text would be read out again.
        WaitingText.Text = text;
        var heard = answer.Kind is SongAnswerKind.Early or SongAnswerKind.Paused;
        HeardPanel.Visibility = Shown(heard);
        var seconds = Math.Min(answer.Seconds, GenreRange.SecondsNeeded);
        Heard.Value = seconds / GenreRange.SecondsNeeded;
        HeardText.Text = $"{Math.Floor(seconds):0} of {GenreRange.SecondsNeeded:0} seconds";
        OffButtons.Visibility = Shown(answer.Kind == SongAnswerKind.Off);
        HearAgainButton.Visibility = Shown(answer.Kind == SongAnswerKind.CantHear);
    }

    private string Quoted => $"“{_asked}”";

    private void OnNotNow(object sender, RoutedEventArgs e)
    {
        Clear();
        Request.Focus();
    }

    private void OnTurnOn(object sender, RoutedEventArgs e)
    {
        _host.Song!.TurnOn();
        AskAgain();
    }

    private void OnHearAgain(object sender, RoutedEventArgs e)
    {
        _host.Song!.Retry();
        AskAgain();
    }

    private void AskAgain()
    {
        if (_answer is { Kind: not SongAnswerKind.Ready } answer) Refresh(_host.Song!.Ask(answer.Topic));
        Request.Focus(); // The button that was pressed is gone.
    }

    // ---------- The answer ----------

    private void ShowAnswer(string headline)
    {
        var (answer, report) = (_answer!, _answer!.Report!);
        ShowMessage(null);
        Show(Answer);
        Asked.Text = Quoted;
        Headline.Text = headline;
        Reasons.Children.Clear();
        foreach (var reason in report.Reasons)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(Cell(reason.Who, 0, 14, bold: true));
            row.Children.Add(Cell(reason.What, 1, 14, Soft));
            Reasons.Children.Add(row);
        }
        FixPanel.Visibility = Shown(ShowsFix);
        NormalButtons.Visibility = Shown(!ShowsFix);
        Hint.Text = ShowsFix ? $"Adjust it, like “{LessWords}”" : _hintTexts[_hint];
        if (!ShowsFix)
        {
            EndCompare();
            TryLessButton.Content = report.Topic switch { SongTopic.Boomy => "Try less bass", SongTopic.Muddy => "Try less low mids", _ => "Try softer highs" };
            return;
        }
        Plan.Text = report.Plan;
        CopyButton.Content = "Copy for Equalizer APO";
        _after = true;
        ShowFix();
        _preview.RunNow();
    }

    private static readonly Brush Soft = Frozen(0xC8, 0xC8, 0xD2);

    private static TextBlock Cell(string text, int column, double size, Brush? color = null, bool bold = false, bool right = false)
    {
        var cell = new TextBlock
        {
            Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
        };
        if (color != null) cell.Foreground = color;
        Grid.SetColumn(cell, column);
        return cell;
    }

    /// <summary>The curve, the filters and the buttons, for the size and the intensity in use.</summary>
    private void ShowFix()
    {
        var (answer, report, changes) = (_answer!, _answer!.Report!, Changes);
        var (now, with) = (answer.Song([]), answer.Song(Filters));
        SongCurve.Show(hz => now.ResponseDb(answer.Sound, hz), hz => with.ResponseDb(answer.Sound, hz), report.Spot);
        System.Windows.Automation.AutomationProperties.SetName(SongCurve, changes.Count == 0 ? "Equalizer curve, without changes"
            : "Equalizer curve. " + string.Join(". ", changes.Select(c => $"{SongReport.Hz(c.Filter.Fc)}, {Db(c.Filter.GainDb)} dB")));
        SongPercent.Text = $"{SongStrength.Value:0}%";

        FilterRows.Children.Clear();
        foreach (var (cut, filter) in changes)
        {
            var row = new Grid();
            foreach (var width in FilterColumns) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            row.Children.Add(Cell(cut.Why, 0, 14));
            row.Children.Add(Cell("Peak", 1, 14));
            row.Children.Add(Cell($"{filter.Fc.ToString("0.#", CultureInfo.InvariantCulture)} Hz", 2, 14, right: true));
            row.Children.Add(Cell($"{Db(filter.GainDb)} dB", 3, 14, right: true));
            row.Children.Add(Cell(filter.Q.ToString("0.0#", CultureInfo.InvariantCulture), 4, 14, right: true));
            FilterRows.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7), Child = row });
        }
        var (before, after) = (Db(answer.Preamp([])), Db(answer.Preamp(Filters)));
        PreampText.Text = $"Pre-amp {after} dB{(before == after ? ", the same as now" : "")}. " +
            (answer.HasMore || answer.Others.Count > 0 || answer.Headphones.Count > 0 ? "Copying includes everything else you hear now." : $"Copying includes the {answer.Preset} preset.");
        ShowFilterToggle();
        ShowUse();
    }

    private static readonly Brush Line = Frozen(0x34, 0x32, 0x3D);
    private static readonly GridLength[] FilterColumns = [new(1, GridUnitType.Star), new(70), new(90), new(80), new(50)];

    private static string Db(double db) => (Math.Round(db, 1) + 0.0).ToString("+0.0;−0.0;0.0", CultureInfo.InvariantCulture);

    private void ShowFilterToggle()
    {
        var open = FiltersPanel.Visibility == Visibility.Visible;
        var count = Changes.Count;
        FiltersChevron.Data = Geometry.Parse(open ? "M1,3 L5,7 L9,3" : "M3,1 L7,5 L3,9");
        FiltersToggleText.Text = open ? "Hide the filters" : count == 2 ? "Show the 2 filters" : "Show the filter";
        FiltersToggle.IsEnabled = count > 0;
        CopyButton.IsEnabled = count > 0;
    }

    private string KeptText(bool remembered) => remembered
        ? $"In use. It will start this way next time you play {_answer!.Track}." : "In use while this song plays.";

    private void ShowUse()
    {
        var kept = Kept;
        var other = _answer!.Songs is { } genre ? $"Other {genre} songs" : "Other songs";
        KeepText.Text = kept ? _keptText : $"Only for this song. {other} keep the preset as it is.";
        KeepButton.Content = kept ? "Undo" : "Use for this song";
        KeepButton.Appearance = kept ? Wpf.Ui.Controls.ControlAppearance.Secondary : Wpf.Ui.Controls.ControlAppearance.Primary;
        KeepButton.IsEnabled = !IsListening && (kept || Changes.Count > 0);
    }

    private void OnSongStrength(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_answer?.Report is null || !ShowsFix) return;
        CopyButton.Content = "Copy for Equalizer APO";
        ShowFix();
        _preview.Request();
    }

    private void PreviewSong()
    {
        if (!ShowsFix) return;
        _comparing = true;
        SongNotice.Text = _host.Song!.Compare(_answer!, Filters, _after) ? "Same loudness" : "Preview unavailable. Check the output in Settings.";
        SongBefore.Appearance = _after ? Wpf.Ui.Controls.ControlAppearance.Secondary : Wpf.Ui.Controls.ControlAppearance.Primary;
        SongAfter.Appearance = _after ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
    }

    private void OnTryLess(object sender, RoutedEventArgs e) => TryLess(_answer!.Topic switch
    {
        SongTopic.Boomy => "Less bass", SongTopic.Muddy => "Less low mids", _ => "Softer highs",
    });

    private void TryLess(string words)
    {
        _plain = true;
        _asked = words;
        SetWords("");
        ShowAnswer(_answer!.Topic switch
        {
            SongTopic.Boomy => "A bit less bass, on top of the preset",
            SongTopic.Muddy => "A bit less of the low mids, on top of the preset",
            _ => "Softer highs, on top of the preset",
        });
        Request.Focus();
    }

    private void OnTune(object sender, RoutedEventArgs e)
    {
        OpenMySound = true;
        Close();
    }

    private void OnFilters(object sender, RoutedEventArgs e)
    {
        FiltersPanel.Visibility = Shown(FiltersPanel.Visibility != Visibility.Visible);
        ShowFilterToggle();
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            SetClipboard(_answer!.Copy(Filters));
            CopyButton.Content = "Copied";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            Debug.WriteLine(ex); // Another app has the clipboard open.
            CopyButton.Content = "Couldn’t copy. Try again";
        }
    }

    private void OnKeep(object sender, RoutedEventArgs e)
    {
        var undo = Kept;
        var filters = Filters;
        var result = _host.Song!.Keep(_answer!, undo ? [] : filters);
        if (result == KeepResult.Failed)
        {
            ShowMessage("I couldn’t change this song. Ask again.");
            return;
        }
        _used = undo ? null : filters;
        _keptText = KeptText(result == KeepResult.Remembered);
        ShowUse();
        // What was just chosen is what should be heard.
        _after = !undo;
        _preview.RunNow();
    }

    private static Visibility Shown(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
}

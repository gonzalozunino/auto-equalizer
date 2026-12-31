using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Listening;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna;

/// <summary>The user says or types what they're listening for, hears the change, and keeps it for this session or as a preset.</summary>
public partial class AssistantWindow
{
    private static readonly string[] Hints =
        ["Dinner with friends, keep it soft", "More bass, clearer vocals", "Working, I need to focus", "It sounds too harsh", "House party"];

    private const string SongHint = "More bass, or why does this sound boomy?";
    private readonly string[] _hintTexts = Hints;

    private static Brush Lit => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Accent);
    private static Brush LitInk => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.OnAccent);
    private static Brush Unlit => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Elevated);
    private static Brush UnlitInk => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Muted);
    private static Brush Listening => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Accent);
    private static Brush Quiet => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Muted);
    private static Brush Bright => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Ink);

    private readonly AssistantHost _host;
    private readonly VoiceInput _voice;
    private readonly PreviewThrottle _preview;
    private readonly QuickCompare _quick;
    private readonly DispatcherTimer _hints;
    private int _hint;
    private SoundSuggestion? _suggestion;
    private string _answered = ""; // The words the suggestion is for.
    private bool _closed;
    private int _revision;

    public AssistantWindow(AssistantHost host) : this(host, new VoiceInput()) { }

    internal AssistantWindow(AssistantHost host, VoiceInput voice)
    {
        _host = host;
        _voice = voice;
        Themes.ThemeManager.EnsureResources();
        InitializeComponent();
        _preview = new PreviewThrottle(() =>
        {
            if (!_closed && !IsListening) Comparing?.Adjust();
        });
        _quick = new QuickCompare(Sides, host.Player(false), change => _host.Compare(UpdateCurve(), change), _host.EndCompare);
        _quick.Changed += () => UseButton.Appearance = Suggests(_quick);
        StartUsual();
        host.MusicChanged += OnMusicChanged;
        Closed += (_, _) => host.MusicChanged -= OnMusicChanged;
        MaxHeight = SystemParameters.WorkArea.Height + 2 * Edge;
        ShowBasis();
        host.Changed += OnBasisChanged;
        Closed += (_, _) => host.Changed -= OnBasisChanged;
        if (host.Song != null) _hintTexts = [SongHint, .. Hints];
        Hint.Text = _hintTexts[0];
        _hints = new DispatcherTimer(TimeSpan.FromSeconds(3.2), DispatcherPriority.Background, (_, _) =>
        {
            if (Request.Text.Length == 0 && !ShowsFix) Hint.Text = _hintTexts[_hint = (_hint + 1) % _hintTexts.Length];
        }, Dispatcher) { IsEnabled = SystemParameters.ClientAreaAnimation };
        StartSong();
        Loaded += (_, _) =>
        {
            if (host.Session is { } session)
            {
                Request.Text = session.Phrase;
                SetStrength((int)Math.Round(session.Intensity * 100));
                Show(session.Suggestion, inUse: true);
            }
            Request.Focus();
            Request.SelectAll();
            if (SystemParameters.ClientAreaAnimation) PlayOpening();
        };
        // The close button must not stick out of the round corner.
        Body.SizeChanged += (_, e) => Body.Clip = new RectangleGeometry(new Rect(e.NewSize), Frame.CornerRadius.TopLeft, Frame.CornerRadius.TopLeft);
        // It grows when there is a suggestion: keep the buttons on screen.
        SizeChanged += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            if (Top + ActualHeight - Edge > area.Bottom) Top = Math.Max(area.Top, area.Bottom - ActualHeight + 2 * Edge) - Edge;
        };
    }

    /// <summary>What to use, once the dialog ends with true.</summary>
    public SoundSession? Result { get; private set; }

    /// <summary>The user wants it as a preset instead of for this session.</summary>
    public bool AsPreset { get; private set; }

    /// <summary>Room around the window for its shadow.</summary>
    private const double Edge = 24;

    /// <summary>The color border of the box draws itself. The box can be used meanwhile.</summary>
    internal void PlayOpening()
    {
        var border = Composer.BorderBrush;
        Composer.BorderBrush = Brushes.Transparent;
        Opening.Visibility = Visibility.Visible;
        Opening.Play(() =>
        {
            Composer.BorderBrush = border;
            Opening.Visibility = Visibility.Collapsed;
        });
    }

    private void OnDrag(object sender, MouseButtonEventArgs e) => DragMove();
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // ---------- Words ----------

    private string Phrase => string.Join(' ', Request.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        _revision++; // An answer on its way is for the old words.
        Hint.Visibility = Request.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowMessage(null);
        RefreshSend();
    }

    private void RefreshSend()
    {
        // Lit while there is something new to send.
        var lit = Phrase.Length > 0 && !IsListening && (_suggestion == null || Phrase != _answered);
        SendButton.Background = lit ? Lit : Unlit;
        SendButton.Foreground = lit ? LitInk : UnlitInk;
    }

    private void OnRequestKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (!Request.IsReadOnly && Request.Text.Length < Request.MaxLength) Request.SelectedText = Environment.NewLine;
            Request.CaretIndex = Request.SelectionStart + Request.SelectionLength;
            return;
        }
        OnSend(sender, e);
    }

    private void OnExample(object sender, RoutedEventArgs e)
    {
        StopListening(discard: true);
        Request.Text = ((Button)sender).Content.ToString()!;
        OnSend(sender, e);
    }

    private async void OnSend(object sender, RoutedEventArgs e)
    {
        if (IsListening)
        {
            StopListening();
            return;
        }
        await SuggestAsync();
    }

    private async Task SuggestAsync()
    {
        var phrase = Phrase;
        if (phrase.Length == 0)
        {
            Request.Focus();
            return;
        }
        if (AnswersSong(phrase)) return;
        var revision = ++_revision;
        var (suggestion, feedback) = await Task.Run(() =>
        {
            var result = SoundAssistant.Suggest(phrase, out var message);
            return (result, message);
        });
        if (_closed || revision != _revision) return;
        if (suggestion != null) Show(suggestion);
        else
        {
            Clear();
            ShowMessage(_host.Song != null && feedback == SoundAssistant.NoMatch
                ? "I couldn’t match that to a sound. Try “why does this sound boomy?” or “more bass”." : feedback);
        }
    }

    private void ShowMessage(string? text, bool microphone = false)
    {
        Message.Text = text ?? "";
        Message.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        MicSettings.Visibility = microphone ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Suggestion ----------

    /// <summary>One of the panels below the box: the start, a suggestion, or an answer about the song.</summary>
    private void Show(FrameworkElement view)
    {
        foreach (var panel in new FrameworkElement[] { Start, Found, Waiting, Answer }) panel.Visibility = Shown(panel == view);
        Heading.Visibility = Shown(view == Start);
        Words.MinHeight = view == Start ? 50 : 25; // The answer needs the room.
        ShowContext();
    }

    private void Show(SoundSuggestion suggestion, bool inUse = false)
    {
        _answer = null;
        _suggestion = suggestion;
        _answered = Phrase;
        ShowMessage(null);
        Summary.Text = suggestion.Description;
        Show(Found);
        UseButton.Content = _host.Session == null ? "Use for this session" : "Update session";
        RefreshSend();
        StartAtUsual(suggestion, inUse);
        UpdateCurve();
        _preview.Cancel();
        _songQuick?.End(restore: false);
        _quick.Begin();
    }

    private void Clear()
    {
        _suggestion = null;
        _answer = null;
        _preview.Cancel();
        EndCompare();
        Curve.OutputGains = null;
        Show(Start);
        Hint.Text = _hintTexts[_hint];
        RefreshSend();
    }

    /// <summary>The comparison on screen, or null.</summary>
    internal QuickCompare? Comparing => _answer is not null ? ShowsFix ? _songQuick : null : _suggestion is not null ? _quick : null;

    /// <summary>The button that uses it stands out, unless the user preferred the other one without knowing which it was.</summary>
    private static Wpf.Ui.Controls.ControlAppearance Suggests(QuickCompare quick) =>
        quick.Favors ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;

    private void EndCompare()
    {
        _quick.End();
        _songQuick?.End();
    }

    private void OnMusicChanged()
    {
        _quick.MusicChanged();
        _songQuick?.MusicChanged();
    }

    private void ShowBasis()
    {
        Curve.Gains = _host.Basis;
        ShowContext();
    }

    private void OnBasisChanged()
    {
        if (_closed) return;
        ShowBasis();
        if (_suggestion == null) return;
        if (_usualGenre != _host.Genre) RefreshUsual(_suggestion);
        UpdateCurve();
        _quick.Refresh(); // Nothing of the previous song may stay.
    }

    private double[] UpdateCurve()
    {
        Percent.Text = $"{Strength.Value:0}%";
        var gains = _suggestion!.Apply(_host.Basis, Strength.Value / 100);
        Curve.OutputGains = gains;
        return gains;
    }

    private void OnStrength(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suggestion == null) return;
        if (!_byApp) _moved = true;
        ShowUsual();
        UpdateCurve();
        if (!_byApp) _preview.Request();
    }

    private void OnUse(object sender, RoutedEventArgs e) => Finish(asPreset: false);
    private void OnPreset(object sender, RoutedEventArgs e) => Finish(asPreset: true);

    private void Finish(bool asPreset)
    {
        if (_suggestion == null || IsListening) return;
        if (asPreset) _turnedDown = null; // The preset editor learns by itself.
        else CountUse();
        // The words may have been edited since: the session is what was suggested and heard.
        Result = new SoundSession(_answered, _suggestion, Strength.Value / 100);
        AsPreset = asPreset;
        DialogResult = true;
    }

    // ---------- Voice ----------

    private static readonly TimeSpan LongestTalk = TimeSpan.FromSeconds(12), LongestSilence = TimeSpan.FromSeconds(6);

    private ListeningTurn? _turn;
    private bool IsListening => _turn != null;

    private void OnMic(object sender, RoutedEventArgs e)
    {
        if (IsListening) StopListening();
        else _ = ListenAsync();
    }

    /// <summary>Stops recording. What was heard is read and suggested, unless it's discarded.</summary>
    private void StopListening(bool discard = false)
    {
        if (_turn is not { } turn) return;
        turn.Stopped = true;
        if (!discard) return;
        turn.Cancel();
        EndListening(turn);
    }

    /// <summary>Brings the music and the box back. Does nothing if another turn has started since.</summary>
    private void EndListening(ListeningTurn turn)
    {
        if (_turn != turn) return;
        _turn = null;
        _host.SetListening(false);
        if (_closed) return;
        ShowQuiet();
        Comparing?.Rest();
    }

    private async Task ListenAsync()
    {
        using var turn = new ListeningTurn();
        _turn = turn;
        var before = Request.Text;
        ShowMessage(null);
        _preview.Cancel();
        Comparing?.Hold();
        _host.SetListening(true);
        ShowListening("Listening. Music is turned down for a moment");
        var problem = "";
        IDisposable? microphone = null;
        var reading = Task.CompletedTask;
        try
        {
            reading = Task.Run(_voice.Prepare);
            microphone = await Task.Run(() => _voice.Open(turn.Hear, () => turn.Failed = true));
            var clock = Stopwatch.StartNew();
            var read = 0;
            while (!turn.Stopped && !turn.Failed && !turn.Finished && clock.Elapsed < LongestTalk && (turn.Heard || clock.Elapsed < LongestSilence))
            {
                await Task.Delay(60);
                ShowLevel(turn.Level);
                if (!reading.IsCompleted || !turn.Heard || turn.Length < read + 8000) continue;
                // Show the words as they come. The last reading, below, is the one that counts.
                await reading;
                var soFar = turn.Samples();
                read = soFar.Length;
                reading = ReadSoFarAsync(turn, soFar);
            }
            var device = microphone;
            microphone = null;
            await Task.Run(device.Dispose);
            turn.Token.ThrowIfCancellationRequested();
            _host.SetListening(false);
            await reading;
            if (!turn.Heard) problem = turn.Failed ? "The microphone stopped. Try again, or type it." : "I didn't hear anything. Try again, or type it.";
            else
            {
                ShowListening("One moment");
                var all = turn.Samples();
                var text = await Task.Run(() => _voice.Transcribe(all, turn.Token));
                turn.Token.ThrowIfCancellationRequested();
                if (text.Length == 0) problem = "I didn't catch that. Try again, or type it.";
                else SetWords(text);
            }
        }
        catch (OperationCanceledException)
        {
            return; // Something else took over, or the window closed.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Debug.WriteLine(ex.GetType()); // Never what was said.
            turn.Cancel();
            problem = turn.Length > 0 ? "Voice isn't available on this PC. You can type it."
                : ex is UnauthorizedAccessException ? "Windows is blocking the microphone." : "I couldn't open a microphone.";
        }
        finally
        {
            if (microphone != null) await Task.Run(microphone.Dispose);
            EndListening(turn);
        }
        if (_closed) return;
        if (problem.Length == 0)
        {
            await SuggestAsync();
            return;
        }
        Request.Text = before;
        ShowMessage(problem, microphone: turn.Length == 0);
    }

    private async Task ReadSoFarAsync(ListeningTurn turn, float[] samples)
    {
        var text = await Task.Run(() => _voice.Transcribe(samples, turn.Token));
        if (text.Length > 0 && !turn.Token.IsCancellationRequested) SetWords(text);
    }

    private void SetWords(string text)
    {
        Request.Text = text.Length > Request.MaxLength ? text[..Request.MaxLength] : text;
        Request.CaretIndex = Request.Text.Length;
    }

    private void ShowListening(string text)
    {
        Request.IsReadOnly = true;
        Hint.Text = "Say what you're listening for";
        Context.Text = text;
        Context.Foreground = Bright;
        Moments.Visibility = Visibility.Collapsed;
        Context.Visibility = Level.Visibility = Visibility.Visible;
        MicButton.Background = Listening;
        MicIcon.Visibility = Visibility.Collapsed;
        StopIcon.Visibility = Visibility.Visible;
        MicButton.ToolTip = "Stop listening";
        System.Windows.Automation.AutomationProperties.SetName(MicButton, "Stop listening");
        EnableAnswers(false);
        RefreshSend();
    }

    private void ShowQuiet()
    {
        Request.IsReadOnly = false;
        Hint.Text = ShowsFix ? $"Adjust it, like “{LessWords}”" : _hintTexts[_hint];
        ShowContext();
        Level.Visibility = Visibility.Collapsed;
        MicButton.Background = Unlit;
        MicIcon.Visibility = Visibility.Visible;
        StopIcon.Visibility = Visibility.Collapsed;
        MicButton.ToolTip = "Say it instead";
        System.Windows.Automation.AutomationProperties.SetName(MicButton, "Say it instead");
        EnableAnswers(true);
        RefreshSend();
        Request.Focus();
    }

    private void EnableAnswers(bool on)
    {
        PresetButton.IsEnabled = UseButton.IsEnabled = UsualLine.IsEnabled = Offer.IsEnabled = Sides.IsEnabled = SongSides.IsEnabled = Strength.IsEnabled = SongStrength.IsEnabled =
            TryLessButton.IsEnabled = TuneButton.IsEnabled = on;
        if (_answer?.Report is not null && ShowsFix) ShowUse();
    }

    private void ShowContext()
    {
        if (IsListening) return;
        // At the start, the moments take its place.
        Moments.Visibility = Start.Visibility;
        Context.Visibility = Shown(Start.Visibility != Visibility.Visible);
        Context.Text = _answer is { Track.Length: > 0, Kind: not SongAnswerKind.NoSong } answer ? $"{answer.Track}, {answer.Preset}" : _host.Track is { } track ? $"{track}, {_host.Preset}" : _host.Preset;
        Context.Foreground = Quiet;
    }

    private static readonly double[] BarShare = [0.55, 0.9, 1, 0.75, 0.5];

    private void ShowLevel(double level)
    {
        for (var i = 0; i < BarShare.Length; i++) ((Rectangle)Level.Children[i]).Height = 4 + 16 * level * BarShare[i];
    }

    private void OnMicSettings(object sender, RoutedEventArgs e)
    {
        try
        {
            using var settings = Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
        }
        catch (Win32Exception ex) { Debug.WriteLine(ex); }
    }

    // ---------- Closing ----------

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        if (IsListening) StopListening(discard: true);
        else Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        CountTurnedDown();
        _hints.Stop();
        _preview.Cancel();
        StopListening(discard: true);
        _quick.Dispose();
        _songQuick?.Dispose();
        // Waits for a reading in progress, so not here.
        _ = Task.Run(_voice.Dispose);
        base.OnClosed(e);
    }
}

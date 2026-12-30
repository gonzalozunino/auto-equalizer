using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AutoEqualizer.Controls;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Services;

namespace AutoEqualizer.Why;

/// <summary>
/// What the playing song sounds like before the equalizer, compared with typical music and with its genre. It also offers to
/// ease the preset for the song.
/// </summary>
public partial class SongView : UserControl
{
    private const string About = "Compared with typical music, before AutoEqualizer changes anything. Point at a line to see what it means.";
    private const string AboutRange = "Shaded: where most {0} songs are. The line in the middle is typical music. Point at a line to see what it means.";
    private const double FullBar = 12; // dB

    private static readonly Brush Muted = Frozen(Color.FromRgb(0xC8, 0xC8, 0xD2));
    private static readonly Brush Ink = Frozen(Color.FromRgb(0xF3, 0xF3, 0xF5));
    private static readonly Brush Track = Frozen(Color.FromRgb(0x33, 0x33, 0x3E));
    private static readonly Brush Middle = Frozen(Color.FromRgb(0xC1, 0xBE, 0xCD));
    private static readonly Brush ChosenBg = Frozen(Color.FromRgb(0x3A, 0x3A, 0x5C));

    private static readonly Brush UsualBg = Frozen(Color.FromRgb(0x4C, 0x4C, 0x68));
    private static readonly Brush UnusualInk = Frozen(Color.FromRgb(0xFF, 0xDF, 0x9E));
    private static readonly Brush OfferBg = Frozen(Color.FromRgb(0x3F, 0x3F, 0x66));
    private static readonly Brush FitBg = Frozen(Color.FromRgb(0x30, 0x30, 0x39));

    private string _about = About;
    private readonly List<Row> _rows = [];
    private int _hovered = -1, _focused = -1;

    public SongView() => InitializeComponent();

    public event EventHandler? NotNow;
    public event EventHandler? TurnedOn;
    public event EventHandler? Retried;

    /// <summary>What the user answered to the offer, or null when they take the answer back.</summary>
    public event Action<EaseChoice?>? Answered;

    /// <summary>The graph should point at another zone.</summary>
    public event EventHandler? ZoneChanged;

    /// <summary>The zone the user is looking at, or -1.</summary>
    public int Zone => _hovered >= 0 ? _hovered : _focused;

    /// <summary>The user wants to compare without knowing which sound is which.</summary>
    public event EventHandler? BlindRequested;

    /// <summary>The user turned easing by itself on or off.</summary>
    public event Action<bool>? AutomaticChanged;

    /// <param name="remembers">The answers are kept for the next time the song plays.</param>
    /// <param name="test">The blind test of easing.</param>
    /// <param name="automatic">Easing by itself is on, or null if that isn't possible yet.</param>
    public void Show(SongEar ear, bool hasTrack, SongFit fit, bool remembers, BlindTest test, bool? automatic)
    {
        BlindLine.Visibility = Visible(automatic is null && fit.Kind == FitKind.Offer);
        BlindDone.Text = test is { Done: > 0, IsOver: false } ? $", {test.Done} {(test.Done == 1 ? "song" : "songs")} done" : "";
        Automatic.Visibility = Visible(automatic is not null && !fit.Blind && fit.Kind is FitKind.Offer or FitKind.Eased or FitKind.Kept);
        _syncing = true;
        AutomaticToggle.IsChecked = automatic == true;
        _syncing = false;
        var ready = ear.Reading is not null;
        Interrupted.Visibility = Visible(ear.Status == EarStatus.Interrupted);
        Result.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        Message.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        if (ready)
        {
            ShowFit(fit, remembers);
            ShowReading(ear.Reading!, fit.Ranges);
        }
        else
        {
            _hovered = _focused = -1;
            ShowMessage(ear, hasTrack);
        }
    }

    private void ShowMessage(SongEar ear, bool hasTrack)
    {
        (MessageTitle.Text, MessageText.Text) = ear.Status switch
        {
            EarStatus.Off => ("Let AutoEqualizer listen to your music?",
                "It measures how much bass, mids and treble each song has. It listens to your music app only, on this PC. " +
                "The sound is never recorded or sent, and the microphone stays off. It remembers each song's measurements on this PC.\n" +
                "If you play music in a browser, it hears the other tabs too. It pauses when it detects a call."),
            EarStatus.InCall => ("Paused for your call", "It goes on listening to the song when the call ends."),
            EarStatus.Interrupted => ("Listening stopped", "Windows interrupted it. Try again to go on from where it was."),
            EarStatus.CantHear => ("Can't hear the music app",
                "The song may be playing on another device or muted in the app, or this version of Windows may be too old.\n" +
                "Your presets and My Sound still work."),
            EarStatus.Paused => (hasTrack ? "The music is paused" : "Nothing is playing", "Play a song to see what's in it."),
            _ => ("Listening to the song", "It needs about 20 seconds of music for a first answer."),
        };
        Progress.Value = ear.Progress;
        AutomationProperties.SetName(Progress, MessageTitle.Text);
        Progress.Visibility = Visible(ear.Status == EarStatus.Listening);
        Buttons.Visibility = Visible(ear.Status is EarStatus.Off or EarStatus.CantHear or EarStatus.Interrupted);
        NotNowButton.Visibility = TurnOnButton.Visibility = Visible(ear.Status == EarStatus.Off);
        MessageRetryButton.Visibility = Visible(ear.Status is EarStatus.CantHear or EarStatus.Interrupted);
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void ShowFit(SongFit fit, bool remembers)
    {
        Fit.Visibility = Visible(fit.Kind != FitKind.None);
        OnlyListening.Visibility = Visible(fit.Kind != FitKind.Eased);
        _about = fit.Ranges is null ? About : string.Format(AboutRange, fit.Songs);
        if (fit.Kind == FitKind.None) return;
        // Unchanged text would be read out again every second.
        if (FitTitle.Text != fit.Title) FitTitle.Text = fit.Title;
        FitText.Text = fit.Text(remembers);
        FitText.Visibility = Visible(FitText.Text.Length > 0);
        Fit.Background = fit.Kind == FitKind.Offer ? OfferBg : FitBg;
        KeepButton.Visibility = EaseButton.Visibility = Visible(fit.Kind == FitKind.Offer);
        EaseButton.Content = fit.Action;
        UndoButton.Visibility = Visible(fit.Kind is FitKind.Eased or FitKind.Kept);
    }

    private void ShowReading(SongReading reading, IReadOnlyList<(double Low, double High)>? ranges)
    {
        if (_rows.Count == 0) Build();
        for (var i = 0; i < _rows.Count; i++) _rows[i].Show(reading.Zones[i], ranges?[i]);
        Fact(Mastering, reading.PeaksWord, $" mastering, peaks {reading.PeakOverLoudness:0} dB over the average");
        if (reading.ContrastWord is { } contrast) Fact(Contrast, contrast, " contrast between quiet and loud");
        else Fact(Contrast, "", "Contrast needs a minute of music");
        ShowZone();
    }

    private static void Fact(TextBlock text, string word, string rest)
    {
        text.Inlines.Clear();
        text.Inlines.Add(new Run(word) { FontWeight = FontWeights.SemiBold, Foreground = Ink });
        text.Inlines.Add(rest);
    }

    private void Build()
    {
        for (var i = 0; i < SongZone.All.Count; i++)
        {
            var index = i;
            var row = new Row(SongZone.All[i], Frozen(EqVisualizer.ColorAt(i / (SongZone.All.Count - 1.0))), (Style)FindResource("WhyLine"));
            row.Button.MouseEnter += (_, _) => Point(ref _hovered, index);
            row.Button.GotKeyboardFocus += (_, _) => Point(ref _focused, index);
            row.Button.LostKeyboardFocus += (_, _) => Point(ref _focused, -1);
            row.Button.Click += (_, _) => Point(ref _focused, index);
            _rows.Add(row);
            Zones.Children.Add(row.Button);
        }
    }

    private void Point(ref int which, int zone)
    {
        var before = Zone;
        which = zone;
        if (Zone == before) return;
        ShowZone();
        ZoneChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowZone()
    {
        Meaning.Text = Zone < 0 ? _about : SongZone.All[Zone].Meaning;
        for (var i = 0; i < _rows.Count; i++) _rows[i].Button.Background = i == Zone ? ChosenBg : Brushes.Transparent;
    }

    private void OnLeave(object sender, System.Windows.Input.MouseEventArgs e) => Point(ref _hovered, -1);
    private void OnNotNow(object sender, RoutedEventArgs e) => NotNow?.Invoke(this, EventArgs.Empty);
    private void OnTurnOn(object sender, RoutedEventArgs e) => TurnedOn?.Invoke(this, EventArgs.Empty);
    private void OnEase(object sender, RoutedEventArgs e) => Answer(EaseChoice.Ease, UndoButton);
    private void OnKeep(object sender, RoutedEventArgs e) => Answer(EaseChoice.Keep, UndoButton);
    private void OnUndo(object sender, RoutedEventArgs e) => Answer(null, EaseButton);

    /// <summary>The button that was pressed goes away, so the keyboard moves to the one that takes its place.</summary>
    private void Answer(EaseChoice? choice, UIElement next)
    {
        var keyboard = Fit.IsKeyboardFocusWithin;
        Answered?.Invoke(choice);
        if (keyboard && next.IsVisible) next.Focus();
    }

    private void OnBlind(object sender, RoutedEventArgs e) => BlindRequested?.Invoke(this, EventArgs.Empty);
    private bool _syncing;
    private void OnAutomatic(object sender, RoutedEventArgs e)
    {
        if (!_syncing) AutomaticChanged?.Invoke(AutomaticToggle.IsChecked == true);
    }

    private void OnRetry(object sender, RoutedEventArgs e) => Retried?.Invoke(this, EventArgs.Empty);

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>One zone: its name, its range, a bar that starts in the middle and the difference in words.</summary>
    private sealed class Row
    {
        private readonly SongZone _zone;
        private readonly TextBlock _word = new() { FontSize = 14, Margin = new Thickness(0, 0, 6, 0), TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _bar;
        // The bar takes its share of the left or the right half.
        private readonly ColumnDefinition[] _columns = [new(), new(), new(), new()];
        private readonly Border _usual = new() { Background = UsualBg, CornerRadius = new CornerRadius(5) };
        private readonly ColumnDefinition[] _usualColumns = [new(), new(), new()];

        public Button Button { get; }

        public Row(SongZone zone, Brush color, Style style)
        {
            _zone = zone;
            _bar = new Border { Background = color, CornerRadius = new CornerRadius(5) };
            var bars = new Grid();
            foreach (var column in _columns) bars.ColumnDefinitions.Add(column);
            bars.Children.Add(_bar);
            var scale = new Grid { Height = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            scale.Children.Add(new Border { Background = Track, CornerRadius = new CornerRadius(5), Height = 10 });
            bars.Height = 10;
            var usual = new Grid();
            foreach (var column in _usualColumns) usual.ColumnDefinitions.Add(column);
            Grid.SetColumn(_usual, 1);
            usual.Children.Add(_usual);
            scale.Children.Add(usual);
            scale.Children.Add(bars);
            scale.Children.Add(new Border { Background = Middle, Width = 2 });

            var content = new Grid();
            foreach (var width in new[] { new GridLength(86), new GridLength(116), new GridLength(1, GridUnitType.Star), new GridLength(104) })
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            FrameworkElement[] cells =
            [
                new TextBlock { Text = zone.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = zone.Range, FontSize = 13.5, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center },
                scale, _word,
            ];
            for (var i = 0; i < cells.Length; i++)
            {
                Grid.SetColumn(cells[i], i);
                content.Children.Add(cells[i]);
            }
            Button = new Button { Style = style, Height = 34, Content = content };
        }

        /// <param name="range">Where most songs of the genre are, or null to compare only with typical music.</param>
        public void Show(double db, (double Low, double High)? range)
        {
            var share = Math.Min(1, Math.Abs(db) / FullBar);
            var word = range is not { } r ? SongZone.Describe(db) : db > r.High ? "Above usual" : db < r.Low ? "Below usual" : "Usual";
            var typical = word is "Typical" or "Usual";
            _usual.Visibility = Visible(range is not null);
            if (range is { } usual)
            {
                double Place(double at) => (Math.Clamp(at, -FullBar, FullBar) + FullBar) / (2 * FullBar);
                double[] parts = [Place(usual.Low), Place(usual.High) - Place(usual.Low), 1 - Place(usual.High)];
                for (var i = 0; i < parts.Length; i++) _usualColumns[i].Width = new GridLength(parts[i], GridUnitType.Star);
            }
            double[] stars = db < 0 ? [1 - share, share, 1, 0] : [1, 0, share, 1 - share];
            for (var i = 0; i < stars.Length; i++) _columns[i].Width = new GridLength(stars[i], GridUnitType.Star);
            Grid.SetColumn(_bar, db < 0 ? 1 : 2);
            _bar.Opacity = typical && range is null ? 0.55 : 1;
            _bar.Margin = new Thickness(0, range is null ? 0 : 2, 0, range is null ? 0 : 2);
            _word.Text = word;
            _word.Foreground = typical ? Muted : range is null ? Ink : UnusualInk;
            AutomationProperties.SetName(Button, $"{_zone.Name}, {_zone.Range}. {word}. {_zone.Meaning}");
        }
    }
}

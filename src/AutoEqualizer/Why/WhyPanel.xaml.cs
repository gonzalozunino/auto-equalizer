using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.Why;

/// <summary>
/// Lists what shapes the sound of the playing song, in the order it's applied. The window's graph shows one line at a
/// time: the one under the mouse, or the last one clicked. Another tab, <see cref="SongView"/>, tells what the song itself
/// sounds like. Its only control that changes the sound is the answer to an offer there.
/// </summary>
public partial class WhyPanel : UserControl
{
    /// <summary>On opening, how long each line waits for the next one.</summary>
    internal static readonly TimeSpan StepTime = TimeSpan.FromSeconds(0.5);
    /// <summary>Follows Windows and app motion settings. Tests override it because CI Windows has animations off.</summary>
    internal static Func<bool> Animates { get; set; } = () =>
        SystemParameters.ClientAreaAnimation && Themes.ThemeManager.CurrentMotion.AllowsCurveTransitions;
    private const double LineHeight = 60;
    private static readonly TimeSpan GrowTime = TimeSpan.FromSeconds(0.35);
    private static readonly TimeSpan MoveTime = TimeSpan.FromSeconds(0.22);

    private static Brush ChosenBg => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.AccentSoft);
    private static Brush DiscBg => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.AccentSoft);
    private static Brush ResultDiscBg => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Accent);
    private static Brush Lilac => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Accent);
    private static Brush OnResultDisc => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.OnAccent);
    private static Brush Rail => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.LineStrong);
    private static Brush Ink => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Ink);
    private static Brush Muted => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Muted);
    private static Brush EffectColor => Themes.ThemeManager.FrozenBrush(Themes.ThemeManager.Current.Accent);

    private readonly DispatcherTimer _steps;
    private readonly List<Line> _lines = [];
    private IReadOnlyList<WhyRow> _rows = [];
    private int _step = -1; // The line being added while it opens, or -1.
    private SoundLayerKind? _pinned; // Null is the result.
    private Line? _hovered;
    private (WhyRow Row, double Range)? _shown;
    private bool _subscribedTheme;

    public WhyPanel()
    {
        InitializeComponent();
        _steps = new DispatcherTimer(StepTime, DispatcherPriority.Render, (_, _) => NextStep(), Dispatcher) { IsEnabled = false };
        Loaded += (_, _) =>
        {
            if (_subscribedTheme) return;
            _subscribedTheme = true;
            Themes.ThemeManager.Changed += OnThemeChanged;
        };
        Unloaded += (_, _) =>
        {
            if (!_subscribedTheme) return;
            _subscribedTheme = false;
            Themes.ThemeManager.Changed -= OnThemeChanged;
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsOpen) return;
        ShowTab(ShowsSong);
        if (!ShowsSong && _rows.Count > 0)
        {
            Build();
            ShowCurrent();
        }
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    /// <summary>It's open on the song's own sound, not on what the app does to it.</summary>
    public bool ShowsSong { get; private set; }

    /// <summary>The correction under all the lines. It fixes the headphones, so it isn't one more change to the song.</summary>
    public HeadphoneSetting? Headphones
    {
        set
        {
            _headphones = value?.Filters is null ? "" : $"Under all this, your headphones are corrected: {value.Correction.Name}, at {value.Amount * 100:0}%.";
            RefreshHeadphones();
        }
    }

    private string _headphones = "";

    private void RefreshHeadphones()
    {
        HeadphonesNote.Text = _headphones;
        HeadphonesNote.Visibility = _headphones.Length > 0 && !ShowsSong ? Visibility.Visible : Visibility.Collapsed;
    }

    public event EventHandler? Done;

    /// <summary>The user chose the other tab: true for the song's own sound.</summary>
    public event Action<bool>? TabChosen;

    public delegate void ShowRow(WhyRow row, double range, TimeSpan time, bool grow);

    /// <summary>The graph should show this line. The range is in dB and fits all of them.</summary>
    public event ShowRow? Shown;

    public void Open(IReadOnlyList<WhyRow> rows)
    {
        _rows = rows;
        _pinned = null;
        _shown = null;
        ShowTab(song: false);
        Visibility = Visibility.Visible;
        _step = rows.Count > 1 && Animates() ? 0 : -1;
        Build();
        _steps.IsEnabled = _step >= 0;
        ShowCurrent();
    }

    /// <summary>Opens on what the song itself sounds like.</summary>
    public void OpenSong()
    {
        _steps.Stop();
        _step = -1;
        _hovered = null;
        ShowTab(song: true);
        Visibility = Visibility.Visible;
    }

    private void ShowTab(bool song)
    {
        if (song != ShowsSong) Scroll.ScrollToTop();
        ShowsSong = song;
        Song.Visibility = song ? Visibility.Visible : Visibility.Collapsed;
        Lines.Visibility = song ? Visibility.Collapsed : Visibility.Visible;
        if (song) Note.Visibility = Visibility.Collapsed;
        RefreshHeadphones();
        foreach (var (tab, open) in new[] { (SongTab, song), (WhyTab, !song) })
        {
            tab.Background = open ? ChosenBg : Brushes.Transparent;
            tab.Foreground = open ? Ink : Muted;
            AutomationProperties.SetItemStatus(tab, open ? "Selected" : "");
        }
    }

    private void OnSongTab(object sender, RoutedEventArgs e)
    {
        if (!ShowsSong) TabChosen?.Invoke(true);
    }

    private void OnWhyTab(object sender, RoutedEventArgs e)
    {
        if (ShowsSong) TabChosen?.Invoke(false);
    }

    public void Close()
    {
        _steps.Stop();
        _step = -1;
        _hovered = null;
        ShowsSong = false;
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Something changed while it's open. The line being looked at stays, if it's still there.</summary>
    public void Update(IReadOnlyList<WhyRow> rows)
    {
        if (rows.Count == _rows.Count && rows.Zip(_rows).All(pair => pair.First.SameAs(pair.Second))) return;
        var sameLines = rows.Select(r => r.Kind).SequenceEqual(_rows.Select(r => r.Kind));
        _rows = rows;
        if (sameLines)
        {
            for (var i = 0; i < _lines.Count; i++) _lines[i].Show(rows[i], Biggest);
            RefreshNote();
        }
        else
        {
            FinishOpening();
            if (rows.All(r => r.Kind != _pinned)) _pinned = null;
            var focused = _lines.Find(l => l.Button.IsKeyboardFocused)?.Row.Kind;
            var hadFocus = _lines.Any(l => l.Button.IsKeyboardFocused);
            Build();
            if (hadFocus) (_lines.Find(l => l.Row.Kind == focused) ?? _lines[^1]).Button.Focus();
        }
        ShowCurrent();
    }

    private void Build()
    {
        _hovered = null;
        Lines.Children.Clear();
        _lines.Clear();
        Lines.MinHeight = _rows.Count * LineHeight; // The graph keeps its size while the lines come in.
        for (var i = 0; i < (_step < 0 ? _rows.Count : _step + 1); i++) AddLine(i);
        RefreshNote();
    }

    private void AddLine(int index)
    {
        var line = new Line(index, _rows.Count, (Style)FindResource("WhyLine"));
        line.Show(_rows[index], Biggest);
        line.Button.Click += (_, _) => Pin(line);
        line.Button.GotKeyboardFocus += (_, _) => { if (_step < 0) Pin(line); };
        line.Button.MouseEnter += (_, _) =>
        {
            if (_step >= 0) return;
            _hovered = line;
            ShowCurrent();
        };
        _lines.Add(line);
        Lines.Children.Add(line.Button);
        if (_step >= 0) line.Enter();
    }

    private void RefreshNote()
    {
        Note.Visibility = _rows.Count > 1 ? Visibility.Collapsed : Visibility.Visible;
        Note.Text = _rows.Count > 0 && _rows[0].After.All(db => db == 0)
            ? $"This preset adds nothing{(_headphones.Length > 0 ? "" : ", so the song keeps its original tone")}. Sessions and My Sound show up here when you use them."
            : "Nothing else is changing the sound right now. Sessions and My Sound show up here when you use them.";
    }

    private void NextStep()
    {
        _step++;
        AddLine(_step);
        ShowCurrent();
        if (_step < _rows.Count - 1) return;
        _steps.Stop();
        _step = -1;
    }

    /// <summary>Puts in the lines that were still to come.</summary>
    private void FinishOpening()
    {
        _steps.Stop();
        _step = -1;
        for (var i = _lines.Count; i < _rows.Count; i++) AddLine(i);
    }

    private void Pin(Line line)
    {
        _pinned = line.Row.Kind;
        _hovered = null;
        if (_step >= 0) FinishOpening();
        ShowCurrent();
    }

    private void OnLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_hovered == null) return;
        _hovered = null;
        ShowCurrent();
    }

    private void OnDone(object sender, RoutedEventArgs e) => Done?.Invoke(this, EventArgs.Empty);

    private double Biggest => _rows.Max(r => r.After.Select((db, i) => Math.Abs(db - r.Before[i])).Max());

    private void ShowCurrent()
    {
        var current = _step >= 0 ? _lines[^1] : _hovered ?? _lines.Find(l => l.Row.Kind == _pinned) ?? _lines[^1];
        foreach (var line in _lines) line.Button.Background = line == current && _rows.Count > 1 ? ChosenBg : Brushes.Transparent;
        var range = _rows.All(r => r.Before.Concat(r.After).All(db => Math.Abs(db) <= 6)) ? 6.0 : 12.0;
        if (_shown is { } shown && shown.Range == range && shown.Row.SameAs(current.Row)) return;
        _shown = (current.Row, range);
        // The result compares with the original, not with the line before it: that one moves there.
        var grow = _step >= 0 && current.Row.Kind != null;
        Shown?.Invoke(current.Row, range, _step >= 0 ? GrowTime : MoveTime, grow);
    }

    /// <summary>The controls of one line.</summary>
    private sealed class Line
    {
        private readonly TextBlock _name = new() { FontSize = 15.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _why = new() { FontSize = 14, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _effect = new()
        {
            FontSize = 14, Foreground = EffectColor, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right,
            TextWrapping = TextWrapping.Wrap, MaxWidth = 230, Margin = new Thickness(12, 0, 14, 0),
        };
        private readonly ChangeCurve _curve = new() { Width = 100, Height = 40, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _disc = new() { Width = 36, Height = 36, CornerRadius = new CornerRadius(18) };

        public Button Button { get; }
        public WhyRow Row { get; private set; } = null!;

        public Line(int index, int count, Style style)
        {
            var mark = new Grid { Width = 36, Margin = new Thickness(0, 0, 13, 0) };
            // The rail that joins the lines goes from the first disc to the last one.
            if (count > 1)
                mark.Children.Add(new Rectangle
                {
                    Width = 2, Fill = Rail, Height = index == 0 || index == count - 1 ? LineHeight / 2 : LineHeight,
                    VerticalAlignment = index == 0 ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                });
            mark.Children.Add(_disc);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(_name);
            text.Children.Add(_why);

            var content = new DockPanel();
            DockPanel.SetDock(mark, Dock.Left);
            DockPanel.SetDock(_curve, Dock.Right);
            DockPanel.SetDock(_effect, Dock.Right);
            content.Children.Add(mark);
            content.Children.Add(_curve);
            content.Children.Add(_effect);
            content.Children.Add(text);
            Button = new Button { Style = style, Height = LineHeight, Content = content };
        }

        public void Show(WhyRow row, double range)
        {
            Row = row;
            _name.Text = row.Name;
            _why.Text = row.Why;
            _effect.Text = row.Effect;
            _curve.Show(row.After.Select((db, i) => db - row.Before[i]).ToArray(), range);
            _disc.Background = row.Kind == null ? ResultDiscBg : DiscBg;
            _disc.Child = Icon(row.Kind);
            AutomationProperties.SetName(Button, $"{row.Name}. {row.Why}. {row.Effect}");
        }

        /// <summary>Slides in from the line above.</summary>
        public void Enter()
        {
            var time = TimeSpan.FromSeconds(0.28);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var move = new TranslateTransform();
            Button.RenderTransform = move;
            Button.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time));
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6, 0, time) { EasingFunction = ease });
        }

        private static Path Icon(SoundLayerKind? kind)
        {
            var icon = new Path
            {
                Width = 17, Height = 17, Stretch = Stretch.Uniform, Stroke = kind == null ? OnResultDisc : Lilac, StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Data = Geometry.Parse(kind switch
                {
                    SoundLayerKind.Preset => "M4,12 V16 M8,6 V16 M12,9 V16 M16,4 V16",
                    SoundLayerKind.MySound => "M6,2 C6,8 14,12 14,18 M14,2 C14,8 6,12 6,18 M7.5,5 H12.5 M7.5,15 H12.5",
                    SoundLayerKind.LowVolume => "M3,8 V12 H6 L10,15.5 V4.5 L6,8 Z M13.5,7.5 A3.5,3.5 0 0 1 13.5,12.5",
                    SoundLayerKind.Song or SoundLayerKind.SongFix => "M3,10 V12 M6.5,8 V14 M10,4.5 V17.5 M13.5,7 V15 M17,9.5 V12.5",
                    SoundLayerKind.Adjustment => "M5,2 V7 M5,11 V18 M15,2 V10 M15,14 V18 M2.5,9 H7.5 M12.5,12 H17.5",
                    SoundLayerKind.Session => "M8,3 Q9,10 16,11 Q9,12 8,19 Q7,12 0,11 Q7,10 8,3 Z M16,0 Q16.5,3.5 20,4 Q16.5,4.5 16,8 Q15.5,4.5 12,4 Q15.5,3.5 16,0 Z",
                    _ => "M3,14 V11 A7,7 0 0 1 17,11 V14 M3,12.5 H5.5 V17.5 H4.5 A1.5,1.5 0 0 1 3,16 Z M17,12.5 H14.5 V17.5 H15.5 A1.5,1.5 0 0 0 17,16 Z",
                }),
            };
            if (kind != SoundLayerKind.Session) return icon;
            icon.Stroke = null;
            icon.Fill = Lilac;
            return icon;
        }
    }
}

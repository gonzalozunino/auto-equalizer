using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>Which layer of a dual-curve EQ graph is isolated non-destructively.</summary>
public enum EqCurveLayer { None, Applied, Preset }

/// <summary>
/// Draws a 10-band EQ as bars plus a smooth curve, and animates between presets.
/// Respects <see cref="ThemeManager.Current"/> colors and <see cref="ThemeManager.CurrentMotion"/>.
/// </summary>
public sealed partial class EqVisualizer : FrameworkElement
{
    private static readonly Typeface LabelFace = new("Segoe UI Variable Text, Segoe UI");
    private static readonly Typeface BoldLabelFace = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    internal static Brush CurveBrush => MakeCurveBrush(ThemeManager.Current);

    private readonly double[] _display = new double[EqBands.Count];
    private readonly double[] _target = new double[EqBands.Count];
    private Brush[] _barBrushes = [];
    private Brush _curveBrush = Brushes.Transparent;
    private Pen _curvePen = null!;
    private Pen _glowPen = null!;
    private Pen _bigCurvePen = null!;
    private Pen _bigGlowPen = null!;
    private Pen _zeroPen = null!;
    private Pen _gridPen = null!;
    private Pen _presetPen = null!;
    private Pen _presetHighlightPen = null!;
    private Pen _ghostPen = null!;
    private Brush _labelBrush = Brushes.Transparent;
    private Brush _zeroLabelBrush = Brushes.Transparent;
    private Brush _zoneBrush = Brushes.Transparent;
    private Brush _dotFill = Brushes.Transparent;
    private Pen _dotStroke = null!;
    private bool _themeSubscribed;
    private bool _animating;
    private TimeSpan _lastFrame;
    private double _phase;
    private int _band = -1;
    private IReadOnlyList<double>? _outputGains;

    // A comparison shows the actual settings, without the live animation of the ordinary display.
    public IReadOnlyList<double>? OutputGains
    {
        get => _outputGains;
        set
        {
            if (ReferenceEquals(value, _outputGains)) return;
            _outputGains = value;
            if (_change != null) return; // Takes effect when the explanation ends.
            RefreshLive();
            if (value == null)
            {
                SelectBand(-1);
                EnsureAnimation();
            }
            else
            {
                StopAnimation();
                for (int i = 0; i < EqBands.Count; i++) _display[i] = value[i];
                if (_drag is { } drag) _display[drag.Band] = drag.Gain; // This one is a moment old.
                SelectBand(_band);
            }
            InvalidateVisual();
        }
    }

    /// <summary>A change to explain: from the dashed curve to the solid one, with the difference shaded.</summary>
    /// <param name="ShowChange">The numbers are what each band changes, not where it ends.</param>
    /// <param name="Range">The scale, in dB, that fits every change shown together, so it doesn't jump between them.</param>
    public sealed record Change(IReadOnlyList<double> Before, IReadOnlyList<double> After, bool ShowChange, double Range)
    {
        /// <summary>A song against typical music: named zones take the place of the bands and their numbers.</summary>
        public bool IsSong { get; private init; }
        /// <summary>There's no song to draw yet, only typical music.</summary>
        public bool IsEmpty { get; private init; }
        /// <summary>The zone to point out, or -1.</summary>
        public int Zone { get; private init; } = -1;

        public static Change OfSong(IReadOnlyList<double>? bands, int zone)
        {
            var flat = new double[EqBands.Count];
            // A band without any sound would fall off the graph.
            var song = bands?.Select(db => Math.Clamp(db, -EqPreset.MaxGain, EqPreset.MaxGain)).ToArray() ?? flat;
            return new Change(flat, song, false, song.All(db => Math.Abs(db) <= 6) ? 6 : EqPreset.MaxGain)
                { IsSong = true, IsEmpty = bands is null, Zone = zone };
        }
    }

    private Change? _change;
    private readonly double[] _before = new double[EqBands.Count];
    private readonly double[] _fromDisplay = new double[EqBands.Count];
    private readonly double[] _fromBefore = new double[EqBands.Count];
    private TimeSpan _moveTime;
    private TimeSpan? _moveStart;

    public Change? Explained => _change;

    /// <summary>Takes the place of the ordinary curves until it's called with null.</summary>
    /// <param name="time">How long the curves take to get there.</param>
    /// <param name="grow">The solid curve grows out of the dashed one, instead of moving from where it is.</param>
    public void Explain(Change? change, TimeSpan time = default, bool grow = false)
    {
        if (change == null && _change == null) return;
        StopAnimation();
        var first = _change == null;
        _change = change;
        SelectBand(-1);
        RefreshLive();
        if (change == null)
        {
            if (OutputGains is { } output)
                for (var i = 0; i < _display.Length; i++) _display[i] = output[i];
            EnsureAnimation();
            InvalidateVisual();
            return;
        }
        for (var i = 0; i < _before.Length; i++)
        {
            if (first || grow) _before[i] = change.Before[i];
            if (grow) _display[i] = change.Before[i];
        }
        _display.CopyTo(_fromDisplay, 0);
        _before.CopyTo(_fromBefore, 0);
        _moveStart = null;
        _moveTime = Why.WhyPanel.Animates() && ThemeManager.CurrentMotion.AllowsCurveTransitions && CanAnimate ? time : TimeSpan.Zero;
        if (_moveTime > TimeSpan.Zero)
        {
            _animating = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnFrame;
        }
        else Move(1);
        InvalidateVisual();
    }

    private void Move(double progress)
    {
        var eased = 1 - Math.Pow(1 - progress, 3);
        for (var i = 0; i < _display.Length; i++)
        {
            _display[i] = _fromDisplay[i] + (_change!.After[i] - _fromDisplay[i]) * eased;
            _before[i] = _fromBefore[i] + (_change.Before[i] - _fromBefore[i]) * eased;
        }
    }

    /// <summary>Shows two curves with their values, without the live animation.</summary>
    private bool Compares => _outputGains != null || _change != null;

    private bool CanAnimate => IsLoaded && IsVisible && _hostWindow?.WindowState != WindowState.Minimized;

    private Window? _hostWindow;

    public EqVisualizer()
    {
        RebuildVisuals();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) PauseAndSettle();
            else EnsureAnimation();
        };
        Unloaded += (_, _) =>
        {
            PauseAndSettle();
            DetachHostWindow();
            if (_themeSubscribed)
            {
                _themeSubscribed = false;
                ThemeManager.Changed -= OnThemeChanged;
            }
        };
        Loaded += (_, _) =>
        {
            AttachHostWindow();
            if (!_themeSubscribed)
            {
                _themeSubscribed = true;
                ThemeManager.Changed += OnThemeChanged;
            }
            RebuildVisuals();
            EnsureAnimation();
        };
        ToolTipService.SetInitialShowDelay(this, 100);
        ToolTipService.SetShowDuration(this, 60000);
        MouseMove += (_, e) =>
        {
            if (_drag is not null)
            {
                Drag(e.GetPosition(this));
                return;
            }
            if (!Compares && !CanMove) return;
            int band = BandAt(e.GetPosition(this));
            if (band != _band) SelectBand(band);
        };
        MouseLeave += (_, _) => { if (!IsKeyboardFocused && _drag is null) SelectBand(-1); };
        GotKeyboardFocus += (_, _) => SelectBand(Math.Max(0, _band));
        LostKeyboardFocus += (_, _) => SelectBand(-1);
    }

    private void AttachHostWindow()
    {
        DetachHostWindow();
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is not null) _hostWindow.StateChanged += OnHostWindowStateChanged;
    }

    private void DetachHostWindow()
    {
        if (_hostWindow is null) return;
        _hostWindow.StateChanged -= OnHostWindowStateChanged;
        _hostWindow = null;
    }

    private void OnHostWindowStateChanged(object? sender, EventArgs e)
    {
        if (_hostWindow?.WindowState == WindowState.Minimized) PauseAndSettle();
        else EnsureAnimation();
    }

    private void PauseAndSettle()
    {
        StopAnimation();
        if (_change != null)
        {
            Move(1);
        }
        else if (_outputGains is { } output)
        {
            for (var i = 0; i < _display.Length; i++)
                _display[i] = i < output.Count ? output[i] : 0;
        }
        else if (!IsSettled())
        {
            Array.Copy(_target, _display, _display.Length);
        }
        InvalidateVisual();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        RebuildVisuals();
        if (!CanAnimate || !ThemeManager.CurrentMotion.AllowsCurveTransitions)
        {
            PauseAndSettle();
        }
        else if (!ThemeManager.CurrentMotion.AllowsLiveVisualizer && !Compares && IsSettled())
        {
            StopAnimation();
        }
        else if (_change == null)
        {
            EnsureAnimation();
        }
        InvalidateVisual();
    }

    private void RebuildVisuals()
    {
        var p = ThemeManager.Current;
        _curveBrush = MakeCurveBrush(p);
        _curvePen = Freeze(new Pen(_curveBrush, 2.5) { LineJoin = PenLineJoin.Round });
        _glowPen = Freeze(new Pen(_curveBrush, 9) { LineJoin = PenLineJoin.Round });
        _bigCurvePen = Freeze(new Pen(_curveBrush, 3.5) { LineJoin = PenLineJoin.Round });
        _bigGlowPen = Freeze(new Pen(_curveBrush, 12) { LineJoin = PenLineJoin.Round });
        _zeroPen = Freeze(new Pen(ThemeManager.FrozenBrush(p.GridMajor), 1) { DashStyle = new DashStyle([4, 4], 0) });
        _gridPen = Freeze(new Pen(ThemeManager.FrozenBrush(p.GridMinor), 1));
        _presetPen = Freeze(new Pen(ThemeManager.FrozenBrush(p.Muted), 2) { DashStyle = new DashStyle([3, 2], 0) });
        _presetHighlightPen = Freeze(new Pen(ThemeManager.FrozenBrush(p.Ink), 2.6) { DashStyle = new DashStyle([3, 2], 0), LineJoin = PenLineJoin.Round });
        _ghostPen = Freeze(new Pen(ThemeManager.FrozenBrush(p.Secondary), 2.2) { DashStyle = new DashStyle([4, 3], 0), LineJoin = PenLineJoin.Round });
        _labelBrush = ThemeManager.FrozenBrush(p.Muted);
        _zeroLabelBrush = ThemeManager.FrozenBrush(p.Ink);
        _zoneBrush = ThemeManager.FrozenBrush(p.AccentSoft);
        _dotFill = ThemeManager.FrozenBrush(p.Surface);
        _dotStroke = Freeze(new Pen(ThemeManager.FrozenBrush(p.Accent), 2));

        byte topAlpha = p.IsDark ? (byte)155 : (byte)130;
        byte botAlpha = p.IsDark ? (byte)32 : (byte)22;
        _barBrushes = Enumerable.Range(0, EqBands.Count).Select(i =>
        {
            var c = ColorAt(i / (double)(EqBands.Count - 1), p);
            return (Brush)Freeze(new LinearGradientBrush(
                Color.FromArgb(topAlpha, c.R, c.G, c.B), Color.FromArgb(botAlpha, c.R, c.G, c.B), 90));
        }).ToArray();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (CanMove && MoveByKey(e.Key))
        {
            e.Handled = true;
            return;
        }
        if ((!Compares && !CanMove) || e.Key is not (Key.Left or Key.Right)) return;
        SelectBand(Math.Clamp(_band + (e.Key == Key.Right ? 1 : -1), 0, EqBands.Count - 1));
        e.Handled = true;
    }

    private static string Db(double value) => value.ToString("+0.0;-0.0;0", CultureInfo.InvariantCulture);

    private void SelectBand(int band)
    {
        _band = band;
        var text = band >= 0 && _change is { IsSong: true }
            ? _change.IsEmpty ? null : $"{EqBands.Frequencies[band]} Hz    {Db(_change.After[band])} dB against typical music"
            : band >= 0 && _change != null
            ? $"{EqBands.Frequencies[band]} Hz    Before {Db(_change.Before[band])} dB    After {Db(_change.After[band])} dB"
            : band >= 0 && OutputGains != null && Gains != null
            ? $"{EqBands.Frequencies[band]} Hz    Preset {Db(Gains[band])} dB    Output {Db(OutputGains[band])} dB"
            : null;
        ToolTip = _drag is null ? text : null; // The bubble says it.
        AutomationProperties.SetName(this, text ?? (band >= 0 && CanMove ? $"{BandName(band)}, {Db(ShownGain(band))} dB" : "Equalizer"));
        InvalidateVisual();
    }

    public static readonly DependencyProperty GainsProperty = DependencyProperty.Register(
        nameof(Gains), typeof(IReadOnlyList<double>), typeof(EqVisualizer),
        new PropertyMetadata(null, (d, _) => ((EqVisualizer)d).OnGainsChanged()));

    public IReadOnlyList<double>? Gains
    {
        get => (IReadOnlyList<double>?)GetValue(GainsProperty);
        set => SetValue(GainsProperty, value);
    }

    public static readonly DependencyProperty ShowLabelsProperty = DependencyProperty.Register(
        nameof(ShowLabels), typeof(bool), typeof(EqVisualizer),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool ShowLabels
    {
        get => (bool)GetValue(ShowLabelsProperty);
        set => SetValue(ShowLabelsProperty, value);
    }

    public static readonly DependencyProperty IsLiveProperty = DependencyProperty.Register(
        nameof(IsLive), typeof(bool), typeof(EqVisualizer),
        new PropertyMetadata(false, (d, _) => ((EqVisualizer)d).EnsureAnimation()));

    public bool IsLive
    {
        get => (bool)GetValue(IsLiveProperty);
        set => SetValue(IsLiveProperty, value);
    }

    public static readonly DependencyProperty IsolatedLayerProperty = DependencyProperty.Register(
        nameof(IsolatedLayer), typeof(EqCurveLayer), typeof(EqVisualizer),
        new FrameworkPropertyMetadata(EqCurveLayer.None, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Temporarily isolates one layer of a dual-curve graph without changing playback.</summary>
    public EqCurveLayer IsolatedLayer
    {
        get => (EqCurveLayer)GetValue(IsolatedLayerProperty);
        set => SetValue(IsolatedLayerProperty, value);
    }

    private bool _hoverExpandedRange;

    internal double DisplayRange => CurrentDisplayRange();
    internal Rect PlotBounds => Plot();
    internal Rect? LastGhostBounds { get; private set; }

    public static readonly DependencyProperty HoverGainsProperty = DependencyProperty.Register(
        nameof(HoverGains), typeof(IReadOnlyList<double>), typeof(EqVisualizer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((EqVisualizer)d).OnHoverGainsChanged()));

    /// <summary>Optional ghost preview curve shown while hovering or focusing another preset card.</summary>
    public IReadOnlyList<double>? HoverGains
    {
        get => (IReadOnlyList<double>?)GetValue(HoverGainsProperty);
        set => SetValue(HoverGainsProperty, value);
    }

    private void OnHoverGainsChanged()
    {
        if (HoverGains is null || HoverGains.Count < EqBands.Count)
        {
            _hoverExpandedRange = false;
            LastGhostBounds = null;
        }
        else if (HoverGains.Any(v => Math.Abs(v) > 6))
        {
            _hoverExpandedRange = true;
        }
    }

    private double CurrentDisplayRange()
    {
        if (StudioScale) return EqPreset.MaxGain;
        if (_change != null) return _change.Range;
        var ghost = HoverGains;
        double maxHover = ghost is { Count: > 0 } ? ghost.Max(Math.Abs) : 0;
        bool fitsSix = Compares
            && !_hoverExpandedRange
            && maxHover <= 6
            && _target.All(v => Math.Abs(v) <= 6)
            && _display.All(v => Math.Abs(v) <= 6);
        if (fitsSix) return 6;
        return Math.Max(EqPreset.MaxGain, Math.Ceiling(maxHover));
    }

    /// <summary>Exposed for UI tests verifying zero idle GPU callbacks under Reduced/Off motion.</summary>
    internal bool IsAnimatingForTesting => _animating;

    /// <summary>Exposed for UI tests verifying transitions settle to their target instead of freezing.</summary>
    internal double[] DisplayGainsForTesting => [.. _display];

    private bool IsSettled()
    {
        for (var i = 0; i < _display.Length; i++)
            if (Math.Abs(_target[i] - _display[i]) > 0.01) return false;
        return true;
    }

    private void OnGainsChanged()
    {
        var gains = Adjusted ?? Gains;
        var moved = false;
        for (var i = 0; i < _target.Length; i++)
        {
            var gain = gains is not null && i < gains.Count ? gains[i] : 0;
            moved |= Math.Abs(gain - _target[i]) > 0.01;
            _target[i] = gain;
        }
        if (moved && !_adjusting) EndDrag(); // Another preset plays: what was grabbed is gone.
        if (_drag is { } drag && !Compares) _display[drag.Band] = _target[drag.Band]; // It stays under the finger.
        if (OutputGains != null) SelectBand(_band);
        if (!ThemeManager.CurrentMotion.AllowsCurveTransitions && !Compares)
        {
            Array.Copy(_target, _display, _display.Length);
            StopAnimation();
            InvalidateVisual();
            return;
        }
        EnsureAnimation();
    }

    private void EnsureAnimation()
    {
        if (!IsLoaded)
        {
            StopAnimation();
            return;
        }
        if (!IsVisible || _hostWindow?.WindowState == WindowState.Minimized)
        {
            PauseAndSettle();
            return;
        }
        if (Compares)
        {
            if (_change == null) StopAnimation();
            return;
        }
        bool liveWobble = IsLive && ThemeManager.CurrentMotion.AllowsLiveVisualizer;
        bool needsTransition = !IsSettled() && ThemeManager.CurrentMotion.AllowsCurveTransitions;
        if (!liveWobble && !needsTransition)
        {
            if (!IsSettled()) Array.Copy(_target, _display, _display.Length);
            StopAnimation();
            InvalidateVisual();
            return;
        }
        if (_animating) return;
        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!CanAnimate)
        {
            PauseAndSettle();
            return;
        }
        var now = ((RenderingEventArgs)e).RenderingTime;
        var dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min((now - _lastFrame).TotalSeconds, 0.1);
        if (now == _lastFrame) return;
        _lastFrame = now;
        if (_change != null)
        {
            _moveStart ??= now;
            var progress = Math.Min((now - _moveStart.Value) / _moveTime, 1);
            Move(progress);
            InvalidateVisual();
            if (progress >= 1) StopAnimation();
            return;
        }

        // Ease toward the target: about 90% of the way in a third of a second.
        var k = 1 - Math.Exp(-7 * dt);
        var settled = true;
        for (var i = 0; i < _display.Length; i++)
        {
            _display[i] += (_target[i] - _display[i]) * k;
            if (Math.Abs(_target[i] - _display[i]) > 0.01) settled = false;
            else _display[i] = _target[i];
        }

        _phase += dt;
        if (Ribbon || StudioScale) UpdateLevels(dt);
        InvalidateVisual();
        if (settled && !(IsLive && ThemeManager.CurrentMotion.AllowsLiveVisualizer)) StopAnimation();
    }

    // Studio keeps five scale marks even when the comparison toolbar is open.
    public bool StudioScale { get; set; }
    public bool Ribbon { get; set; }

    private readonly double[] _levels = new double[SongListener.SpectrumCount];
    private IReadOnlyList<double>? _lastPower;
    private double _age;
    private bool Playing => IsLive && !Compares && ThemeManager.CurrentMotion.AllowsLiveVisualizer;

    private void UpdateLevels(double dt)
    {
        var power = DataContext is Services.AppState { ListenToSongs: true, InCall: false } state
            ? state.SpectrumSource?.LatestPower : null;
        _age = ReferenceEquals(power, _lastPower) ? _age + dt : 0;
        _lastPower = power;
        for (int i = 0; i < _levels.Length; i++)
        {
            // Relative display energy, independent of the EQ gain axis.
            double target = power == null || _age > .22 ? 0 :
                Math.Clamp((10 * Math.Log10(Math.Max(1e-12, power[i])) + 8) / 68, 0, 1);
            var k = 1 - Math.Exp(-dt * (target > _levels[i] ? 34 : 10));
            _levels[i] += (target - _levels[i]) * k;
        }
    }

    private static readonly double[] Edges = Enumerable.Range(0, SongListener.SpectrumCount + 1)
        .Select(SongListener.SpectrumEdgeHz).ToArray();
    private static readonly int[] NodeBins = EqBands.Frequencies.Select(f =>
        Array.FindLastIndex(Edges, hz => hz <= f)).ToArray();
    private static readonly double[] Positions = Edges.Select(hz => Math.Log2(hz / 22.097) / 10).ToArray();

    private void DrawLevels(DrawingContext dc, Point[] points, double bottom, double height)
    {
        if (!Playing) return;
        int offset = Ribbon ? 1 : 0;
        double slot = points[offset + 1].X - points[offset].X;
        double left = points[offset].X - slot / 2;
        for (int i = 0; i < _levels.Length; i++)
        {
            var level = _levels[i];
            var size = level * height * .78;
            if (size < 1) continue;
            double step = (Positions[i + 1] - Positions[i]) * slot * EqBands.Count;
            double x = left + Positions[i] * slot * EqBands.Count;
            dc.PushOpacity(.24 + .38 * level);
            dc.DrawRoundedRectangle(_barBrushes[(int)(Positions[i] * EqBands.Count)], null,
                new Rect(x + step * .17, bottom - size, step * .66, size), step * .3, step * .3);
            dc.Pop();
        }
    }

    private void LightNodes(DrawingContext dc, Point[] points)
    {
        for (int i = 0; i < EqBands.Count; i++)
        {
            var point = points[i + (Ribbon ? 1 : 0)];
            if (Playing)
            {
                double distance = (_phase * 3.5 - i + 20) % 10;
                double glow = _lastPower == null ? Math.Exp(-Math.Pow(Math.Min(distance, 10 - distance), 2)) :
                    _levels[NodeBins[i]];
                double radius = 4 + glow * (ActualHeight < 90 ? 3 : 8);
                dc.PushOpacity(.34 * glow);
                dc.DrawEllipse(_barBrushes[i], null, point, radius, radius);
                dc.Pop();
            }
            if (Ribbon)
            {
                double dot = ActualHeight < 90 ? 1.7 : 3;
                dc.DrawEllipse(_dotFill, _dotStroke, point, dot, dot);
            }
        }
    }

    private void DrawRibbon(DrawingContext dc, double width, double height)
    {
        var full = height;
        height -= LabelRoom;
        var mid = height * 0.5;
        var range = EqPreset.MaxGain;
        var pts = new Point[EqBands.Count + 2];
        for (var i = 0; i < EqBands.Count; i++)
        {
            var x = (i + .5) * width / EqBands.Count;
            pts[i + 1] = new Point(x, mid - _display[i] * height * 0.42 / range);
        }
        pts[0] = new Point(0, pts[1].Y);
        pts[^1] = new Point(width, pts[^2].Y);
        DrawLevels(dc, pts, height - 2, height);
        if (CanMove) dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, full));
        dc.DrawLine(_zeroPen, new Point(0, mid), new Point(width, mid));
        DrawDefault(dc, pts[1..^1], g => mid - g * height * 0.42 / range);
        var floor = pts.Select(pt => new Point(pt.X, mid)).ToArray();
        dc.PushOpacity(0.18);
        dc.DrawGeometry(_curveBrush, null, MiniCurve.Between(pts, floor));
        dc.Pop();
        dc.DrawGeometry(null, _curvePen, MiniCurve.Smooth(pts));
        LightNodes(dc, pts);
        DrawHandles(dc, pts[1..^1], 0, height);
    }

    private Rect Plot()
    {
        var big = ActualHeight >= 400;
        var left = ShowLabels ? (big ? 60.0 : 50.0) : 4;
        var bottom = ShowLabels ? (big ? 34.0 : 30.0) : 4;
        if (StudioScale && ShowLabels && !big) bottom = 23;
        if (Compares && _change is not { IsSong: true } && ActualHeight >= 104) bottom += 20;
        return new Rect(left, 6, Math.Max(1, ActualWidth - left - 6), Math.Max(1, ActualHeight - bottom - 12));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 20 || h < 20) return;

        if (Ribbon)
        {
            DrawRibbon(dc, w, h);
            return;
        }

        var p = ThemeManager.Current;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var labels = ShowLabels;
        var big = h >= 400;
        var compare = Compares;
        IReadOnlyList<double> dashed = _change != null ? _before : Adjusted != null && Gains is { } plain ? plain : _target;
        if (compare || CanMove) dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var plot = Plot();
        var song = _change is { IsSong: true };
        var labelSize = compare && plot.Width < 395 ? 11 : big ? 16 : 14;
        var scaleSize = StudioScale ? Math.Min(labelSize, Math.Max(11, plot.Height / 4.8)) : labelSize;
        var scaleOffset = scaleSize * (StudioScale ? 0.65 : 0.7);
        var labelY = plot.Bottom + (StudioScale ? 4 : 8);
        var zeroY = plot.Top + plot.Height / 2;
        var range = CurrentDisplayRange();
        double Y(double gain) => zeroY - gain / range * (plot.Height / 2);

        // Where a frequency falls: the bands are an octave apart, each in the middle of its slot.
        double X(double hz) => plot.Left + Math.Clamp((0.5 + Math.Log2(hz / 31.25)) / EqBands.Count, 0, 1) * plot.Width;
        if (song && _change!.Zone >= 0)
        {
            var zone = SongZone.All[_change.Zone];
            dc.DrawRoundedRectangle(_zoneBrush, null, new Rect(X(zone.From), plot.Top, X(zone.To) - X(zone.From), plot.Height), 6, 6);
        }

        // Grid
        foreach (var g in new[] { -range, -range / 2, range / 2, range })
        {
            if (!StudioScale && plot.Height < 85 && Math.Abs(g) < range) continue;
            dc.DrawLine(_gridPen, new Point(plot.Left, Y(g)), new Point(plot.Right, Y(g)));
            if (labels) DrawText(dc, $"{g:+0;-0}", new Point(2, Y(g) - scaleOffset), dpi, TextAlignment.Left, scaleSize);
        }
        dc.DrawLine(_zeroPen, new Point(plot.Left, zeroY), new Point(plot.Right, zeroY));
        if (labels) DrawText(dc, "0 dB", new Point(2, zeroY - scaleOffset), dpi, TextAlignment.Left, scaleSize, _zeroLabelBrush, bold: true);

        // Bars
        var n = EqBands.Count;
        var slot = plot.Width / n;
        // Bars stop growing past 64 px, so a maximized window shows an EQ, not ten blocks.
        var barW = Math.Clamp(slot * 0.44, 3, 64);
        var points = new Point[n];
        bool liveWobble = IsLive && !StudioScale && !compare && ThemeManager.CurrentMotion.AllowsLiveVisualizer;
        for (var i = 0; i < n; i++)
        {
            var wobble = liveWobble ? 0.55 * Math.Sin(_phase * (2.1 + i * 0.37) + i * 1.3) : 0;
            var gain = _display[i] + wobble;
            var cx = plot.Left + slot * (i + 0.5);
            var y = Y(gain);
            points[i] = new Point(cx, y);
            var top = Math.Min(y, zeroY);
            var height = Math.Max(2, Math.Abs(y - zeroY));
            if (!compare && !StudioScale)
                dc.DrawRoundedRectangle(_barBrushes[i], null, new Rect(cx - barW / 2, top, barW, height), barW / 3, barW / 3);
            if (compare && i == _band)
                dc.DrawLine(_presetPen, new Point(cx, plot.Top), new Point(cx, plot.Bottom));
            if (labels && !song)
                DrawText(dc, EqBands.Label(EqBands.Frequencies[i]), new Point(cx, labelY), dpi, TextAlignment.Center, labelSize);
            if (compare && !song && h >= 104)
                DrawText(dc, Db(_change is { ShowChange: true } ? _change.After[i] - _change.Before[i] : _change?.After[i] ?? gain),
                    new Point(cx, labelY + 20), dpi, TextAlignment.Center, labelSize,
                    Freeze(new SolidColorBrush(ColorAt(i / (double)(n - 1), p))));
        }
        if (labels && h >= 104 && _change is { ShowChange: true })
            DrawText(dc, "Change", new Point(2, labelY + 20), dpi, TextAlignment.Left, Math.Min(labelSize, 14));

        if (labels && song)
            foreach (var zone in SongZone.All)
                DrawText(dc, zone.Name, new Point((X(zone.From) + X(zone.To)) / 2, labelY), dpi, TextAlignment.Center, labelSize);

        if (StudioScale && !compare) DrawLevels(dc, points, plot.Bottom, plot.Height);
        var isolated = compare ? IsolatedLayer : EqCurveLayer.None;

        // Clip curve strokes and spline inflections to the plot region so previews never overlap legends or axis labels.
        var clipTop = Math.Max(0, plot.Top - 5);
        var curveClipRect = new Rect(
            Math.Max(0, plot.Left - 5),
            clipTop,
            Math.Max(1, Math.Min(w - Math.Max(0, plot.Left - 5), plot.Width + 10)),
            Math.Max(1, Math.Min(h - clipTop, plot.Height + 10)));
        dc.PushClip(new RectangleGeometry(curveClipRect));
        try
        {
            if (compare)
            {
                var from = points.Select((pt, i) => new Point(pt.X, Y(dashed[i]))).ToArray();
                if (_change != null)
                {
                    dc.PushOpacity(isolated == EqCurveLayer.None ? 0.22 : 0.08);
                    dc.DrawGeometry(_curveBrush, null, MiniCurve.Between(points, from));
                    dc.Pop();
                }
                if (isolated == EqCurveLayer.Applied) dc.PushOpacity(0.20);
                dc.DrawGeometry(null, isolated == EqCurveLayer.Preset ? _presetHighlightPen : _presetPen, MiniCurve.Smooth(from));
                if (isolated == EqCurveLayer.Applied) dc.Pop();
            }
            if (_change == null && HoverGains is { } ghost && ghost.Count >= n)
            {
                var ghostPts = new Point[n];
                for (var i = 0; i < n; i++) ghostPts[i] = new Point(points[i].X, Y(ghost[i]));
                var ghostGeometry = MiniCurve.Smooth(ghostPts);
                var ghostBounds = ghostGeometry.Bounds;
                ghostBounds.Intersect(curveClipRect);
                LastGhostBounds = ghostBounds;
                dc.PushOpacity(p.IsDark ? 0.72 : 0.80);
                dc.DrawGeometry(null, _ghostPen, ghostGeometry);
                dc.Pop();
            }
            else
            {
                LastGhostBounds = null;
            }

            if (_change is { IsEmpty: true }) return;
            if (!compare) DrawDefault(dc, points, Y);
            if (StudioScale && _change == null && isolated != EqCurveLayer.Preset)
            {
                dc.PushOpacity(p.IsDark ? 0.19 : 0.12);
                dc.DrawGeometry(_curveBrush, null, MiniCurve.Between(points, points.Select(pt => new Point(pt.X, zeroY)).ToArray()));
                dc.Pop();
            }
            var curve = MiniCurve.Smooth(points);

            if (isolated == EqCurveLayer.Preset) dc.PushOpacity(0.20);
            dc.PushOpacity(p.IsDark ? 0.18 : 0.12);
            dc.DrawGeometry(null, big ? _bigGlowPen : _glowPen, curve);
            dc.Pop();
            dc.DrawGeometry(null, big ? _bigCurvePen : _curvePen, curve);

            if (StudioScale && !compare) LightNodes(dc, points);
            var dot = big ? 4.5 : 3.2;
            for (var i = 0; i < n; i++)
            {
                var radius = i == _band ? dot + 2.5 : dot;
                dc.DrawEllipse(_dotFill, _dotStroke, points[i], radius, radius);
            }
            if (isolated == EqCurveLayer.Preset) dc.Pop();
        }
        finally
        {
            dc.Pop();
        }
        DrawHandles(dc, points, plot.Top, plot.Bottom);
    }

    private void DrawText(DrawingContext dc, string text, Point at, double dpi, TextAlignment align, double size, Brush? brush = null, bool bold = false)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? BoldLabelFace : LabelFace, size, brush ?? _labelBrush, dpi)
        {
            TextAlignment = align,
        };
        dc.DrawText(ft, at);
    }

    internal static Color ColorAt(double t) => ColorAt(t, ThemeManager.Current);

    private static Color ColorAt(double t, ThemePalette p)
    {
        var a = ThemeManager.ToMediaColor(p.Accent);
        var b = ThemeManager.ToMediaColor(p.Secondary);
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    private static Brush MakeCurveBrush(ThemePalette p) => Freeze(new LinearGradientBrush(
        ThemeManager.ToMediaColor(p.Accent),
        ThemeManager.ToMediaColor(p.Secondary),
        new Point(0, 0),
        new Point(1, 0)));

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

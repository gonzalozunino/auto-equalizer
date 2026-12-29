using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.Controls;

/// <summary>
/// Draws a 10-band EQ as glowing bars plus a smooth curve, and animates between presets.
/// While <see cref="IsLive"/> is set the bars move slightly so the display feels alive.
/// </summary>
public sealed class EqVisualizer : FrameworkElement
{
    private static readonly Color[] Palette =
    [
        Color.FromRgb(0x60, 0xCD, 0xFF),
        Color.FromRgb(0x8C, 0x8C, 0xFF),
        Color.FromRgb(0xE6, 0x6E, 0xDC),
    ];

    internal static readonly Brush CurveBrush = Freeze(new LinearGradientBrush(
        new GradientStopCollection(Palette.Select((c, i) => new GradientStop(c, i / (double)(Palette.Length - 1)))),
        new Point(0, 0), new Point(1, 0)));

    private static readonly Pen CurvePen = Freeze(new Pen(CurveBrush, 2.5) { LineJoin = PenLineJoin.Round });
    private static readonly Pen GlowPen = Freeze(new Pen(CurveBrush, 9) { LineJoin = PenLineJoin.Round });
    // A big EQ (maximized window) gets a bolder curve so it doesn't look thin next to the bars.
    private static readonly Pen BigCurvePen = Freeze(new Pen(CurveBrush, 3.5) { LineJoin = PenLineJoin.Round });
    private static readonly Pen BigGlowPen = Freeze(new Pen(CurveBrush, 12) { LineJoin = PenLineJoin.Round });
    private static readonly Pen ZeroPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 1)
        { DashStyle = new DashStyle([4, 4], 0) });
    private static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), 1));
    private static readonly Pen PresetPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(193, 190, 205)), 2)
        { DashStyle = new DashStyle([3, 2], 0) });
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xCF, 0xCF, 0xD8)));
    private static readonly Brush ZoneBrush = Freeze(new SolidColorBrush(Color.FromArgb(41, 0x8C, 0x8C, 0xFF)));
    private static readonly Typeface LabelFace = new("Segoe UI Variable Text, Segoe UI");

    private readonly double[] _display = new double[EqBands.Count];
    private readonly double[] _target = new double[EqBands.Count];
    private readonly Brush[] _barBrushes;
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
            Focusable = value != null;
            if (value == null)
            {
                SelectBand(-1);
                EnsureAnimation();
            }
            else
            {
                StopAnimation();
                for (int i = 0; i < EqBands.Count; i++) _display[i] = value[i];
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
        Focusable = Compares;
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
        _moveTime = Why.WhyPanel.Animates() && IsLoaded ? time : TimeSpan.Zero;
        if (_moveTime > TimeSpan.Zero)
        {
            _animating = true;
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

    public EqVisualizer()
    {
        _barBrushes = Enumerable.Range(0, EqBands.Count).Select(i =>
        {
            var c = ColorAt(i / (double)(EqBands.Count - 1));
            return (Brush)Freeze(new LinearGradientBrush(
                Color.FromArgb(170, c.R, c.G, c.B), Color.FromArgb(40, c.R, c.G, c.B), 90));
        }).ToArray();
        Unloaded += (_, _) =>
        {
            StopAnimation();
            if (_change != null) Move(1); // Don't stay halfway.
        };
        Loaded += (_, _) => EnsureAnimation();
        ToolTipService.SetInitialShowDelay(this, 100);
        ToolTipService.SetShowDuration(this, 60000);
        MouseMove += (_, e) =>
        {
            if (!Compares) return;
            var plot = Plot();
            var p = e.GetPosition(this);
            int band = p.X < plot.Left || p.X >= plot.Right ? -1 : (int)((p.X - plot.Left) / plot.Width * EqBands.Count);
            if (band != _band) SelectBand(band);
        };
        MouseLeave += (_, _) => { if (!IsKeyboardFocused) SelectBand(-1); };
        GotKeyboardFocus += (_, _) => SelectBand(Math.Max(0, _band));
        LostKeyboardFocus += (_, _) => SelectBand(-1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Compares || e.Key is not (Key.Left or Key.Right)) return;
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
        ToolTip = text;
        AutomationProperties.SetName(this, text ?? "Equalizer");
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

    private void OnGainsChanged()
    {
        var gains = Gains;
        for (var i = 0; i < _target.Length; i++)
            _target[i] = gains is not null && i < gains.Count ? gains[i] : 0;
        if (OutputGains != null) SelectBand(_band);
        EnsureAnimation();
    }

    private void EnsureAnimation()
    {
        if (_animating || !IsLoaded || Compares) return;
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
        InvalidateVisual();
        if (settled && !IsLive) StopAnimation();
    }

    private Rect Plot()
    {
        var big = ActualHeight >= 400;
        var left = ShowLabels ? (big ? 60.0 : 50.0) : 4;
        var bottom = ShowLabels ? (big ? 34.0 : 30.0) : 4;
        if (Compares && _change is not { IsSong: true } && ActualHeight >= 104) bottom += 20;
        return new Rect(left, 6, Math.Max(1, ActualWidth - left - 6), Math.Max(1, ActualHeight - bottom - 12));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 20 || h < 20) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var labels = ShowLabels;
        var big = h >= 400;
        var compare = Compares;
        var dashed = _change != null ? _before : _target;
        if (compare) dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var plot = Plot();
        var song = _change is { IsSong: true };
        var labelSize = compare && plot.Width < 395 ? 11 : big ? 16 : 14;
        var zeroY = plot.Top + plot.Height / 2;
        var range = _change != null ? _change.Range : compare && _target.All(v => Math.Abs(v) <= 6) && _display.All(v => Math.Abs(v) <= 6)
            ? 6 : EqPreset.MaxGain;
        double Y(double gain) => zeroY - gain / range * (plot.Height / 2);

        // Where a frequency falls: the bands are an octave apart, each in the middle of its slot.
        double X(double hz) => plot.Left + Math.Clamp((0.5 + Math.Log2(hz / 31.25)) / EqBands.Count, 0, 1) * plot.Width;
        if (song && _change!.Zone >= 0)
        {
            var zone = SongZone.All[_change.Zone];
            dc.DrawRoundedRectangle(ZoneBrush, null, new Rect(X(zone.From), plot.Top, X(zone.To) - X(zone.From), plot.Height), 6, 6);
        }

        // Grid
        foreach (var g in new[] { -range, -range / 2, range / 2, range })
        {
            if (plot.Height < 85 && Math.Abs(g) < range) continue;
            dc.DrawLine(GridPen, new Point(plot.Left, Y(g)), new Point(plot.Right, Y(g)));
            if (labels) DrawText(dc, $"{g:+0;-0}", new Point(2, Y(g) - labelSize * 0.7), dpi, TextAlignment.Left, labelSize);
        }
        dc.DrawLine(ZeroPen, new Point(plot.Left, zeroY), new Point(plot.Right, zeroY));
        if (labels) DrawText(dc, "0 dB", new Point(2, zeroY - labelSize * 0.7), dpi, TextAlignment.Left, labelSize);

        // Bars
        var n = EqBands.Count;
        var slot = plot.Width / n;
        // Bars stop growing past 64 px, so a maximized window shows an EQ, not ten blocks.
        var barW = Math.Clamp(slot * 0.44, 3, 64);
        var points = new Point[n];
        for (var i = 0; i < n; i++)
        {
            var wobble = IsLive && !compare ? 0.55 * Math.Sin(_phase * (2.1 + i * 0.37) + i * 1.3) : 0;
            var gain = _display[i] + wobble;
            var cx = plot.Left + slot * (i + 0.5);
            var y = Y(gain);
            points[i] = new Point(cx, y);
            var top = Math.Min(y, zeroY);
            var height = Math.Max(2, Math.Abs(y - zeroY));
            if (!compare)
                dc.DrawRoundedRectangle(_barBrushes[i], null, new Rect(cx - barW / 2, top, barW, height), barW / 3, barW / 3);
            if (compare && i == _band)
                dc.DrawLine(PresetPen, new Point(cx, plot.Top), new Point(cx, plot.Bottom));
            if (labels && !song)
                DrawText(dc, EqBands.Label(EqBands.Frequencies[i]), new Point(cx, plot.Bottom + 8), dpi, TextAlignment.Center, labelSize);
            if (compare && !song && h >= 104)
                DrawText(dc, Db(_change is { ShowChange: true } ? _change.After[i] - _change.Before[i] : _change?.After[i] ?? gain),
                    new Point(cx, plot.Bottom + 28), dpi, TextAlignment.Center, labelSize,
                    Freeze(new SolidColorBrush(ColorAt(i / (double)(n - 1)))));
        }
        if (labels && h >= 104 && _change is { ShowChange: true })
            DrawText(dc, "Change", new Point(2, plot.Bottom + 28), dpi, TextAlignment.Left, Math.Min(labelSize, 14));

        if (labels && song)
            foreach (var zone in SongZone.All)
                DrawText(dc, zone.Name, new Point((X(zone.From) + X(zone.To)) / 2, plot.Bottom + 8), dpi, TextAlignment.Center, labelSize);

        if (compare)
        {
            var from = points.Select((p, i) => new Point(p.X, Y(dashed[i]))).ToArray();
            if (_change != null)
            {
                dc.PushOpacity(0.26);
                dc.DrawGeometry(CurveBrush, null, MiniCurve.Between(points, from));
                dc.Pop();
            }
            dc.DrawGeometry(null, PresetPen, MiniCurve.Smooth(from));
        }
        if (_change is { IsEmpty: true }) return;
        var curve = MiniCurve.Smooth(points);

        dc.PushOpacity(0.18);
        dc.DrawGeometry(null, big ? BigGlowPen : GlowPen, curve);
        dc.Pop();
        dc.DrawGeometry(null, big ? BigCurvePen : CurvePen, curve);

        var dot = big ? 4.5 : 3;
        for (var i = 0; i < n; i++)
        {
            var radius = i == _band ? dot + 3 : dot;
            dc.DrawEllipse(Brushes.White, null, points[i], radius, radius);
        }
    }

    private static void DrawText(DrawingContext dc, string text, Point at, double dpi, TextAlignment align, double size, Brush? brush = null)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, size, brush ?? LabelBrush, dpi)
        {
            TextAlignment = align,
        };
        dc.DrawText(ft, at);
    }

    internal static Color ColorAt(double t)
    {
        var scaled = t * (Palette.Length - 1);
        var i = Math.Min((int)scaled, Palette.Length - 2);
        var f = scaled - i;
        Color a = Palette[i], b = Palette[i + 1];
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * f), (byte)(a.G + (b.G - a.G) * f), (byte)(a.B + (b.B - a.B) * f));
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

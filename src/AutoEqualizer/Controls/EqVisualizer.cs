using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Core;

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

    private static readonly Brush CurveBrush = Freeze(new LinearGradientBrush(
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
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xCF, 0xCF, 0xD8)));
    private static readonly Typeface LabelFace = new("Segoe UI Variable Text, Segoe UI");

    private readonly double[] _display = new double[EqBands.Count];
    private readonly double[] _target = new double[EqBands.Count];
    private readonly Brush[] _barBrushes;
    private bool _animating;
    private TimeSpan _lastFrame;
    private double _phase;

    public EqVisualizer()
    {
        _barBrushes = Enumerable.Range(0, EqBands.Count).Select(i =>
        {
            var c = ColorAt(i / (double)(EqBands.Count - 1));
            return (Brush)Freeze(new LinearGradientBrush(
                Color.FromArgb(170, c.R, c.G, c.B), Color.FromArgb(40, c.R, c.G, c.B), 90));
        }).ToArray();
        Unloaded += (_, _) => StopAnimation();
        Loaded += (_, _) => EnsureAnimation();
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
        EnsureAnimation();
    }

    private void EnsureAnimation()
    {
        if (_animating || !IsLoaded) return;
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

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 20 || h < 20) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var labels = ShowLabels;
        var big = h >= 400;
        var labelSize = big ? 16 : 14;
        var left = labels ? (big ? 60.0 : 50.0) : 4;
        var bottom = labels ? (big ? 34.0 : 30.0) : 4;
        var plot = new Rect(left, 6, Math.Max(1, w - left - 6), Math.Max(1, h - bottom - 12));
        var zeroY = plot.Top + plot.Height / 2;
        double Y(double gain) => zeroY - gain / EqPreset.MaxGain * (plot.Height / 2);

        // Grid
        foreach (var g in new[] { -12.0, -6, 6, 12 })
        {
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
            var wobble = IsLive ? 0.55 * Math.Sin(_phase * (2.1 + i * 0.37) + i * 1.3) : 0;
            var gain = _display[i] + wobble;
            var cx = plot.Left + slot * (i + 0.5);
            var y = Y(gain);
            points[i] = new Point(cx, y);
            var top = Math.Min(y, zeroY);
            var height = Math.Max(2, Math.Abs(y - zeroY));
            dc.DrawRoundedRectangle(_barBrushes[i], null, new Rect(cx - barW / 2, top, barW, height), barW / 3, barW / 3);
            if (labels)
                DrawText(dc, EqBands.Label(EqBands.Frequencies[i]), new Point(cx, plot.Bottom + 8), dpi, TextAlignment.Center, labelSize);
        }

        // Smooth curve through bar tops (Catmull-Rom converted to Bezier segments)
        var curve = new StreamGeometry();
        using (var ctx = curve.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            for (var i = 0; i < n - 1; i++)
            {
                var p0 = points[Math.Max(0, i - 1)];
                var p1 = points[i];
                var p2 = points[i + 1];
                var p3 = points[Math.Min(n - 1, i + 2)];
                var c1 = new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
                var c2 = new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
                ctx.BezierTo(c1, c2, p2, true, true);
            }
        }
        curve.Freeze();

        dc.PushOpacity(0.18);
        dc.DrawGeometry(null, big ? BigGlowPen : GlowPen, curve);
        dc.Pop();
        dc.DrawGeometry(null, big ? BigCurvePen : CurvePen, curve);

        var dot = big ? 4.5 : 3;
        foreach (var p in points)
            dc.DrawEllipse(Brushes.White, null, p, dot, dot);
    }

    private static void DrawText(DrawingContext dc, string text, Point at, double dpi, TextAlignment align, double size)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, size, LabelBrush, dpi)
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

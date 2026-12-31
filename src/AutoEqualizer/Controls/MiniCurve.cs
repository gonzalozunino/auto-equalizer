using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>The EQ curve that fills a preset card, softly shaded below. The card's name goes over its bottom edge.</summary>
public sealed class MiniCurve : FrameworkElement
{
    private bool _themeSubscribed;

    public MiniCurve()
    {
        Loaded += (_, _) =>
        {
            if (_themeSubscribed) return;
            _themeSubscribed = true;
            ThemeManager.Changed += OnThemeChanged;
            InvalidateVisual();
        };
        Unloaded += (_, _) =>
        {
            if (!_themeSubscribed) return;
            _themeSubscribed = false;
            ThemeManager.Changed -= OnThemeChanged;
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    public static readonly DependencyProperty GainsProperty = DependencyProperty.Register(
        nameof(Gains), typeof(IReadOnlyList<double>), typeof(MiniCurve),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Gains
    {
        get => (IReadOnlyList<double>?)GetValue(GainsProperty);
        set => SetValue(GainsProperty, value);
    }

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(MiniCurve),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public static readonly DependencyProperty HeightPerDbProperty = DependencyProperty.Register(
        nameof(HeightPerDb), typeof(double), typeof(MiniCurve),
        new FrameworkPropertyMetadata(CardScale.Normal, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>How far 1 dB moves the curve, as a share of the card's height. Give every card the same, from <see cref="CardScale"/>.</summary>
    public double HeightPerDb
    {
        get => (double)GetValue(HeightPerDbProperty);
        set => SetValue(HeightPerDbProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 6) return;
        var gains = Gains;
        if (gains is null || gains.Count < 2) return;

        var palette = ThemeManager.Current;
        double corner = Math.Max(4, palette.CardRadius - 1);
        var zeroPen = new Pen(ThemeManager.FrozenBrush(palette.GridMajor), 1) { DashStyle = new DashStyle([3, 4], 0) };
        zeroPen.Freeze();

        double zero = h * CardScale.Zero, perDb = h * HeightPerDb;
        var pts = gains.Select((g, i) => new Point(i * w / (gains.Count - 1), zero - g * perDb)).ToArray();
        var line = Smooth(pts);
        var area = new PathGeometry();
        area.AddGeometry(line);
        var figure = area.Figures[0];
        figure.Segments.Add(new LineSegment(new Point(w, h), false));
        figure.Segments.Add(new LineSegment(new Point(0, h), false));
        figure.IsClosed = figure.IsFilled = true;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), corner, corner));
        dc.PushOpacity(0.13);
        dc.DrawGeometry(Stroke, null, area);
        dc.Pop();
        dc.DrawLine(zeroPen, new Point(0, zero), new Point(w, zero));
        dc.DrawGeometry(null, new Pen(Stroke, 2), line);
        dc.Pop();
    }

    /// <summary>Shape-preserving cubic interpolation through the exact band centers.</summary>
    internal static StreamGeometry Smooth(Point[] p)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(p[0], false, false);
            Follow(ctx, p);
        }
        g.Freeze();
        return g;
    }

    /// <summary>The area between two of those curves.</summary>
    internal static StreamGeometry Between(Point[] a, Point[] b)
    {
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(a[0], true, true);
            Follow(ctx, a);
            var back = b.Reverse().ToArray();
            ctx.LineTo(back[0], false, false);
            Follow(ctx, back);
        }
        g.Freeze();
        return g;
    }

    private static void Follow(StreamGeometryContext ctx, Point[] p)
    {
        for (var i = 0; i < p.Length - 1; i++)
        {
            Point a = p[Math.Max(0, i - 1)], b = p[i], c = p[i + 1], d = p[Math.Min(p.Length - 1, i + 2)];
            static double Slope(Point l, Point m, Point r)
            {
                if (m.X == l.X || r.X == m.X) return 0;
                double u = (m.Y - l.Y) / (m.X - l.X), v = (r.Y - m.Y) / (r.X - m.X);
                return u * v <= 0 ? 0 : 2 * u * v / (u + v);
            }
            double dx = (c.X - b.X) / 3;
            ctx.BezierTo(new Point(b.X + dx, b.Y + dx * Slope(a, b, c)),
                new Point(c.X - dx, c.Y - dx * Slope(b, c, d)), c, true, true);
        }
    }
}

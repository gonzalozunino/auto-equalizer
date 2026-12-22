using System.Windows;
using System.Windows.Media;

namespace AutoEqualizer.Controls;

/// <summary>The EQ curve that fills a preset card, softly shaded below. The card's name goes over its bottom edge.</summary>
public sealed class MiniCurve : FrameworkElement
{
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

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 6) return;
        var gains = Gains;
        if (gains is null || gains.Count < 2) return;

        // Same scale on every card so they can be compared; only presets that wouldn't fit are drawn flatter.
        double zero = h * 0.42, top = h * 0.06, bottom = h * 0.70, perDb = h * 0.052;
        var (max, min) = (gains.Max(), gains.Min());
        if (max > 0) perDb = Math.Min(perDb, (zero - top) / max);
        if (min < 0) perDb = Math.Min(perDb, (bottom - zero) / -min);

        var pts = gains.Select((g, i) => new Point(i * w / (gains.Count - 1), zero - g * perDb)).ToArray();
        var line = Smooth(pts);
        var area = new PathGeometry();
        area.AddGeometry(line);
        var figure = area.Figures[0];
        figure.Segments.Add(new LineSegment(new Point(w, h), false));
        figure.Segments.Add(new LineSegment(new Point(0, h), false));
        figure.IsClosed = figure.IsFilled = true;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), CornerRadius, CornerRadius));
        dc.PushOpacity(0.13);
        dc.DrawGeometry(Stroke, null, area);
        dc.Pop();
        dc.DrawGeometry(null, new Pen(Stroke, 2), line);
        dc.Pop();
    }

    private const double CornerRadius = 9;

    /// <summary>Catmull-Rom spline through the points, as Bezier segments.</summary>
    internal static StreamGeometry Smooth(Point[] p)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(p[0], false, false);
            for (var i = 0; i < p.Length - 1; i++)
            {
                Point a = p[Math.Max(0, i - 1)], b = p[i], c = p[i + 1], d = p[Math.Min(p.Length - 1, i + 2)];
                ctx.BezierTo(new Point(b.X + (c.X - a.X) / 6, b.Y + (c.Y - a.Y) / 6),
                    new Point(c.X - (d.X - b.X) / 6, c.Y - (d.Y - b.Y) / 6), c, true, true);
            }
        }
        g.Freeze();
        return g;
    }
}

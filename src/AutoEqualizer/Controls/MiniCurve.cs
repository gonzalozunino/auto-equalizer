using System.Windows;
using System.Windows.Media;

namespace AutoEqualizer.Controls;

/// <summary>A small smooth EQ curve for preset cards.</summary>
public sealed class MiniCurve : FrameworkElement
{
    private static readonly Pen ZeroPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1)
        { DashStyle = new DashStyle([2, 3], 0) });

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
        var mid = h / 2;
        dc.DrawLine(ZeroPen, new Point(0, mid), new Point(w, mid));

        var gains = Gains;
        if (gains is null || gains.Count < 2) return;
        var pts = gains.Select((g, i) => new Point(4 + i * (w - 8) / (gains.Count - 1), mid - g / 12.0 * (mid - 2) * 1.6))
            .Select(p => new Point(p.X, Math.Clamp(p.Y, 1, h - 1))).ToArray();
        dc.DrawGeometry(null, new Pen(Stroke, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Smooth(pts));
    }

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

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}

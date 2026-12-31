using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>
/// Resolution-independent vector mark for AutoEqualizer ("Living Curve"): a dashed 0 dB horizon,
/// a smooth parametric bell curve in the active accent color, and a peak dot in the secondary accent.
/// </summary>
public sealed class LivingCurveLogo : FrameworkElement
{
    private bool _subscribed;

    public LivingCurveLogo()
    {
        Width = 20;
        Height = 20;
        SnapsToDevicePixels = false;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_subscribed) return;
        _subscribed = true;
        ThemeManager.Changed += OnThemeChanged;
        InvalidateVisual();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed) return;
        _subscribed = false;
        ThemeManager.Changed -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (double.IsNaN(w) || double.IsNaN(h) || w < 4 || h < 4) return;

        double size = Math.Min(w, h);
        double ox = (w - size) * 0.5;
        double oy = (h - size) * 0.5;
        double S(double u) => u / 100.0 * size;
        Point P(double x, double y) => new(ox + S(x), oy + S(y));

        var palette = ThemeManager.Current;
        var horizonPen = new Pen(ThemeManager.FrozenBrush(palette.LineStrong), Math.Max(1.0, S(5)))
        {
            DashStyle = new DashStyle([1.2, 1.2], 0),
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        horizonPen.Freeze();
        dc.DrawLine(horizonPen, P(10, 64), P(90, 64));

        var curve = new StreamGeometry();
        using (var ctx = curve.Open())
        {
            ctx.BeginFigure(P(8, 64), isFilled: false, isClosed: false);
            ctx.BezierTo(P(22, 64), P(30, 64), P(41, 43), isStroked: true, isSmoothJoin: true);
            ctx.BezierTo(P(46, 32), P(52, 24), P(58, 24), isStroked: true, isSmoothJoin: true);
            ctx.BezierTo(P(65, 24), P(71, 43), P(77, 56), isStroked: true, isSmoothJoin: true);
            ctx.BezierTo(P(80, 61), P(84, 64), P(92, 64), isStroked: true, isSmoothJoin: true);
        }
        curve.Freeze();

        var curvePen = new Pen(ThemeManager.FrozenBrush(palette.Accent), Math.Max(1.5, S(10)))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        curvePen.Freeze();
        dc.DrawGeometry(null, curvePen, curve);

        double r = Math.Max(1.4, S(8.5));
        dc.DrawEllipse(ThemeManager.FrozenBrush(palette.Secondary), null, P(58, 24), r, r);
    }
}

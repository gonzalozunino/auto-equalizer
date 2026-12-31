using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Controls;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Why;

/// <summary>A small drawing of what one line changes, above or below no change.</summary>
public sealed class ChangeCurve : FrameworkElement
{
    private Brush _curveBrush = Brushes.Transparent;
    private Pen _line = null!;
    private Pen _zero = null!;
    private bool _subscribed;

    private double[] _change = [];
    private double _range = 6;

    public ChangeCurve()
    {
        RebuildVisuals();
        Loaded += (_, _) =>
        {
            if (!_subscribed)
            {
                _subscribed = true;
                ThemeManager.Changed += OnThemeChanged;
            }
            RebuildVisuals();
            InvalidateVisual();
        };
        Unloaded += (_, _) =>
        {
            if (_subscribed)
            {
                _subscribed = false;
                ThemeManager.Changed -= OnThemeChanged;
            }
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        RebuildVisuals();
        InvalidateVisual();
    }

    private void RebuildVisuals()
    {
        _curveBrush = EqVisualizer.CurveBrush;
        _line = Frozen(new Pen(_curveBrush, 2.2));
        _zero = Frozen(new Pen(ThemeManager.FrozenBrush(ThemeManager.Current.GridMajor), 1) { DashStyle = new DashStyle([3, 3], 0) });
    }

    /// <param name="range">The biggest change, in dB, of all the lines shown together.</param>
    public void Show(double[] change, double range)
    {
        _change = change;
        _range = Math.Max(range, 6);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, middle = h / 2;
        if (w < 10 || h < 6 || _change.Length < 2) return;
        dc.DrawLine(_zero, new Point(0, middle), new Point(w, middle));
        Point[] At(Func<double, double> y) => _change.Select((db, i) => new Point(i * w / (_change.Length - 1), y(db))).ToArray();
        var curve = At(db => middle - db / _range * (middle - 2));
        dc.PushOpacity(0.3);
        dc.DrawGeometry(_curveBrush, null, MiniCurve.Between(curve, At(_ => middle)));
        dc.Pop();
        // A curve without height has no box to spread the colours over, so a flat one is drawn plain.
        if (_change.Any(db => db != 0)) dc.DrawGeometry(null, _line, MiniCurve.Smooth(curve));
    }

    private static Pen Frozen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }
}

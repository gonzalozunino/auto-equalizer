using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Controls;

namespace AutoEqualizer.Why;

/// <summary>A small drawing of what one line changes, above or below no change.</summary>
public sealed class ChangeCurve : FrameworkElement
{
    private static readonly Pen Line = Frozen(new Pen(EqVisualizer.CurveBrush, 2.2));
    private static readonly Pen Zero = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x68)), 1) { DashStyle = new DashStyle([3, 3], 0) });

    private double[] _change = [];
    private double _range = 6;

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
        dc.DrawLine(Zero, new Point(0, middle), new Point(w, middle));
        Point[] At(Func<double, double> y) => _change.Select((db, i) => new Point(i * w / (_change.Length - 1), y(db))).ToArray();
        var curve = At(db => middle - db / _range * (middle - 2));
        dc.PushOpacity(0.3);
        dc.DrawGeometry(EqVisualizer.CurveBrush, null, MiniCurve.Between(curve, At(_ => middle)));
        dc.Pop();
        // A curve without height has no box to spread the colours over, so a flat one is drawn plain.
        if (_change.Any(db => db != 0)) dc.DrawGeometry(null, Line, MiniCurve.Smooth(curve));
    }

    private static Pen Frozen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }
}

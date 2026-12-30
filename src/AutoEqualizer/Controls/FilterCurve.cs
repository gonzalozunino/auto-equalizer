using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Core;

namespace AutoEqualizer.Controls;

/// <summary>
/// The equalizer with a change, solid, and without it, dashed. Unlike <see cref="EqVisualizer"/> it draws every frequency, so it
/// shows filters that fall between the bands. The part that bothers the user, if there's one, is shaded.
/// </summary>
public sealed class FilterCurve : FrameworkElement
{
    private const int Points = 160;
    private const double FromHz = 26, ToHz = 19000;

    private static readonly Pen Curve = Frozen(new Pen(EqVisualizer.CurveBrush, 3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen Dashed = Frozen(new Pen(Solid(0xFF, 0xC1, 0xBE, 0xCD), 2) { DashStyle = new DashStyle([3, 2], 0) });
    private static readonly Pen Grid = Frozen(new Pen(Solid(28, 0xFF, 0xFF, 0xFF), 1)), Zero = Frozen(new Pen(Solid(70, 0xFF, 0xFF, 0xFF), 1));
    private static readonly Brush Label = Solid(0xFF, 0xCF, 0xCF, 0xD8), Spot = Solid(33, 0xFF, 0xCF, 0x7A), SpotLabel = Solid(0xFF, 0xFF, 0xCF, 0x7A);
    private static readonly Typeface Face = new("Segoe UI Variable Text, Segoe UI");

    private Func<double, double>? _now;
    private Func<double, double> _with = _ => 0;
    private (double From, double To, string Name)? _spot;

    /// <param name="now">Gain in dB at a frequency, now. Null if there is nothing to compare with.</param>
    /// <param name="with">The same with the change.</param>
    public void Show(Func<double, double>? now, Func<double, double> with, (double From, double To, string Name)? spot)
    {
        (_now, _with, _spot) = (now, with, spot);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 80 || ActualHeight < 60) return;
        var plot = new Rect(44, 6, ActualWidth - 50, ActualHeight - 32);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Hz(int i) => FromHz * Math.Pow(ToHz / FromHz, i / (Points - 1.0));
        double X(double hz) => plot.Left + Math.Log(Math.Clamp(hz, FromHz, ToHz) / FromHz) / Math.Log(ToHz / FromHz) * plot.Width;
        double[] now = _now is null ? [] : [.. Enumerable.Range(0, Points).Select(i => _now(Hz(i)))], with = [.. Enumerable.Range(0, Points).Select(i => _with(Hz(i)))];
        var range = now.Concat(with).Max(Math.Abs) is var most && most <= 6 ? 6 : most <= 12 ? 12 : 18;
        double Y(double db) => plot.Top + plot.Height / 2 * (1 - Math.Clamp(db / range, -1, 1));

        if (_spot is { } spot)
        {
            dc.DrawRoundedRectangle(Spot, null, new Rect(X(spot.From), plot.Top, X(spot.To) - X(spot.From), plot.Height), 6, 6);
            Text(spot.Name, new Point((X(spot.From) + X(spot.To)) / 2, plot.Bottom - 20), TextAlignment.Center, SpotLabel);
        }
        foreach (var db in new[] { range, range / 2, 0, -range / 2, -range })
        {
            dc.DrawLine(db == 0 ? Zero : Grid, new Point(plot.Left, Y(db)), new Point(plot.Right, Y(db)));
            Text(db == 0 ? "0 dB" : $"{db:+0;-0}", new Point(2, Y(db) - 8), TextAlignment.Left, Label);
        }
        foreach (var hz in EqBands.Frequencies) Text(EqBands.Label(hz), new Point(X(hz), plot.Bottom + 7), TextAlignment.Center, Label);
        if (now.Length > 0) dc.DrawGeometry(null, Dashed, Line(now));
        dc.DrawGeometry(null, Curve, Line(with));

        Geometry Line(double[] db)
        {
            var line = new StreamGeometry();
            using (var draw = line.Open())
            {
                draw.BeginFigure(new Point(X(Hz(0)), Y(db[0])), false, false);
                draw.PolyLineTo([.. db.Skip(1).Select((v, i) => new Point(X(Hz(i + 1)), Y(v)))], true, true);
            }
            line.Freeze();
            return line;
        }

        void Text(string text, Point at, TextAlignment align, Brush brush) =>
            dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12.5, brush, dpi) { TextAlignment = align }, at);
    }

    private static SolidColorBrush Solid(byte a, byte r, byte g, byte b) => Frozen(new SolidColorBrush(Color.FromArgb(a, r, g, b)));

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

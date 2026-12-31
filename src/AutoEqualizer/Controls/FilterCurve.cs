using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Core;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>
/// The equalizer with a change, solid, and without it, dashed. Unlike <see cref="EqVisualizer"/> it draws every frequency, so it
/// shows filters that fall between the bands. The part that bothers the user, if there's one, is shaded.
/// </summary>
public sealed class FilterCurve : FrameworkElement
{
    private const int Points = 160;
    private const double FromHz = 26, ToHz = 19000;

    private static readonly Typeface Face = new("Segoe UI Variable Text, Segoe UI");

    private Pen _curve = null!;
    private Pen _dashed = null!;
    private Pen _grid = null!;
    private Pen _zero = null!;
    private Brush _label = Brushes.Transparent;
    private Brush _spotBrush = Brushes.Transparent;
    private Brush _spotLabel = Brushes.Transparent;
    private bool _subscribed;

    private Func<double, double>? _now;
    private Func<double, double> _with = _ => 0;
    private (double From, double To, string Name)? _spot;

    public FilterCurve()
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
        var p = ThemeManager.Current;
        _curve = Frozen(new Pen(EqVisualizer.CurveBrush, 3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        _dashed = Frozen(new Pen(ThemeManager.FrozenBrush(p.Muted), 2) { DashStyle = new DashStyle([3, 2], 0) });
        _grid = Frozen(new Pen(ThemeManager.FrozenBrush(p.GridMinor), 1));
        _zero = Frozen(new Pen(ThemeManager.FrozenBrush(p.GridMajor), 1));
        _label = ThemeManager.FrozenBrush(p.Muted);
        _spotBrush = ThemeManager.FrozenBrush(p.WarnSoft);
        _spotLabel = ThemeManager.FrozenBrush(p.WarnInk);
    }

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
            dc.DrawRoundedRectangle(_spotBrush, null, new Rect(X(spot.From), plot.Top, X(spot.To) - X(spot.From), plot.Height), 6, 6);
            Text(spot.Name, new Point((X(spot.From) + X(spot.To)) / 2, plot.Bottom - 20), TextAlignment.Center, _spotLabel);
        }
        foreach (var db in new[] { range, range / 2, 0, -range / 2, -range })
        {
            dc.DrawLine(db == 0 ? _zero : _grid, new Point(plot.Left, Y(db)), new Point(plot.Right, Y(db)));
            Text(db == 0 ? "0 dB" : $"{db:+0;-0}", new Point(2, Y(db) - 8), TextAlignment.Left, _label);
        }
        foreach (var hz in EqBands.Frequencies) Text(EqBands.Label(hz), new Point(X(hz), plot.Bottom + 7), TextAlignment.Center, _label);
        if (now.Length > 0) dc.DrawGeometry(null, _dashed, Line(now));
        dc.DrawGeometry(null, _curve, Line(with));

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

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

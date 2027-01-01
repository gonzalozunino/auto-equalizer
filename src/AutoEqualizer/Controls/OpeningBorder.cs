using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using AutoEqualizer.Themes;

namespace AutoEqualizer.Controls;

/// <summary>
/// The color border of a round box, as it opens. A line grows to the right along the top and another to the left along the bottom.
/// When each touches the start of the other, their lights go round once, the whole border glows, and it settles.
/// </summary>
public sealed class OpeningBorder : FrameworkElement
{
    /// <summary>Until the lines touch, the lap after that, and the glow going out.</summary>
    internal static readonly TimeSpan Grow = TimeSpan.FromSeconds(0.5), Lap = TimeSpan.FromSeconds(0.75), Fade = TimeSpan.FromSeconds(0.75);

    private const double Thickness = 1.5, GlowThickness = 7;

    private readonly DrawingVisual _glow = new() { Effect = new BlurEffect { Radius = 22, RenderingBias = RenderingBias.Performance } };
    private readonly DrawingVisual _line = new();
    private readonly Stopwatch _clock = new();
    private Action? _done;

    public OpeningBorder()
    {
        AddVisualChild(_glow);
        AddVisualChild(_line);
        Unloaded += (_, _) => Finish();
    }

    /// <summary>The corner radius of the box, at its outer edge.</summary>
    public double Radius { get; set; }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _glow : _line;

    /// <summary>Plays once and calls <paramref name="done"/>, also if it's closed before the end.</summary>
    public void Play(Action done)
    {
        Finish();
        _done = done;
        _clock.Restart();
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (_clock.Elapsed >= Grow + Lap + Fade) Finish();
        else Draw(_clock.Elapsed);
    }

    private void Finish()
    {
        CompositionTarget.Rendering -= OnFrame;
        _clock.Reset();
        var done = _done;
        _done = null;
        done?.Invoke();
    }

    /// <summary>Draws the moment <paramref name="at"/> after opening.</summary>
    internal void Draw(TimeSpan at)
    {
        if (ActualWidth < 2 * Radius || ActualHeight < 2 * Radius) return;
        var outline = new Outline(new Rect(Thickness / 2, Thickness / 2, ActualWidth - Thickness, ActualHeight - Thickness), Radius - Thickness / 2);
        double lap = Share(at - Grow, Lap), fade = Share(at - Grow - Lap, Fade);
        var brush = Colors(1 - Math.Pow(1 - Share(at - Grow, Lap + Fade), 3));
        using var line = _line.RenderOpen();
        using var glow = _glow.RenderOpen();
        if (at < Grow)
        {
            // It speeds up to the pace of the lap, so that nothing jumps when they touch.
            var length = 0.5 * Math.Pow(at / Grow, Grow / Lap * 2);
            var tip = Math.Min(length, 0.12);
            foreach (var start in new[] { outline.Corner, outline.Corner + 0.5 })
            {
                Stroke(line, brush, 2.2, 1, outline.Part(start, start + length));
                Stroke(glow, brush, GlowThickness, 0.7, outline.Part(start + length - tip, start + length));
            }
            return;
        }
        Stroke(line, brush, 2.7 - 1.2 * fade, 1, outline.Whole);
        var head = outline.Corner + lap;
        foreach (var end in new[] { head, head + 0.5 }) Stroke(glow, brush, GlowThickness, 1 - fade, outline.Part(end - 0.2, end));
        Stroke(glow, brush, GlowThickness, 0.9 * lap * Math.Pow(1 - fade, 1.5), outline.Whole);

        // The theme's colors from left to right, as the box has them, turned round once by the end.
        LinearGradientBrush Colors(double turned)
        {
            var place = Matrix.Identity;
            place.RotateAt(360 * turned, 0.5, 0.5);
            place.Scale(ActualWidth, ActualHeight);
            var colors = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), Transform = new MatrixTransform(place),
                GradientStops = ThemeStops(),
            };
            colors.Freeze();
            return colors;
        }
    }

    /// <summary>The colors of the border the box keeps afterwards, so nothing changes color when it settles.</summary>
    internal GradientStopCollection ThemeStops() => TryFindResource("AeCurveGradientBrush") is GradientBrush box
        ? box.GradientStops
        : [new GradientStop(ThemeManager.ToMediaColor(ThemeManager.Current.Accent), 0), new GradientStop(ThemeManager.ToMediaColor(ThemeManager.Current.Secondary), 1)];

    private static double Share(TimeSpan time, TimeSpan of) => Math.Clamp(time / of, 0, 1);

    private static void Stroke(DrawingContext to, Brush brush, double thickness, double opacity, Geometry shape)
    {
        if (opacity <= 0) return;
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        to.PushOpacity(opacity);
        to.DrawGeometry(null, pen, shape);
        to.Pop();
    }

    /// <summary>A round box measured in shares of its outline, clockwise from the left end of the top side.</summary>
    internal readonly struct Outline(Rect box, double radius)
    {
        private double Across => box.Width - 2 * radius;
        private double Down => box.Height - 2 * radius;
        private double Arc => Math.PI / 2 * radius;
        private double Length => 2 * (Across + Down) + 4 * Arc;

        /// <summary>The middle of the top left corner. Half an outline later is the middle of the bottom right one.</summary>
        public double Corner => -Arc / 2 / Length;

        public Geometry Whole
        {
            get
            {
                var whole = new RectangleGeometry(box, radius, radius);
                whole.Freeze();
                return whole;
            }
        }

        public Geometry Part(double from, double to)
        {
            var steps = Math.Max(1, (int)Math.Ceiling((to - from) * Length / 3));
            var part = new StreamGeometry();
            using (var draw = part.Open())
            {
                draw.BeginFigure(At(from), isFilled: false, isClosed: false);
                for (var i = 1; i <= steps; i++) draw.LineTo(At(from + (to - from) * i / steps), isStroked: true, isSmoothJoin: true);
            }
            part.Freeze();
            return part;
        }

        public Point At(double share)
        {
            var left = (share - Math.Floor(share)) * Length;
            // Each side with the corner after it, turning a quarter each time.
            for (var side = 0; ; side++)
            {
                var straight = side % 2 == 0 ? Across : Down;
                if (left > straight + Arc && side < 3)
                {
                    left -= straight + Arc;
                    continue;
                }
                var angle = Math.Max(0, left - straight) / radius;
                var along = Math.Min(left, straight) + radius * Math.Sin(angle);
                var inward = radius * (1 - Math.Cos(angle));
                return side switch
                {
                    0 => new Point(box.Left + radius + along, box.Top + inward),
                    1 => new Point(box.Right - inward, box.Top + radius + along),
                    2 => new Point(box.Right - radius - along, box.Bottom - inward),
                    _ => new Point(box.Left + inward, box.Bottom - radius - along),
                };
            }
        }
    }
}

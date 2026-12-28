using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AutoEqualizer.Controls;

public partial class TourOverlay : UserControl
{
    private readonly RectangleGeometry _cutout = new() { RadiusX = 11, RadiusY = 11 };
    private readonly RectangleGeometry _bounds = new();
    private FrameworkElement? _target;
    internal FrameworkElement? Target => _target;
    internal FrameworkElement? MenuAnchor { get; set; }
    private static readonly Brush NewsAccent = Frozen(121, 227, 209), IntroAccent = Frozen(181, 173, 255);
    private static readonly Brush NewsRim = Frozen(72, 120, 121), IntroRim = Frozen(107, 102, 149);
    private static readonly Brush NewsBadge = Frozen(26, 64, 65), IntroBadge = Frozen(54, 50, 80);

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
    private Rect _last;
    private Size _cardSize;
    private bool _move;
    private readonly TranslateTransform _slide = new();
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(190);

    public TourOverlay()
    {
        InitializeComponent();
        Shade.Data = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { _bounds, _cutout } };
        Ring.Data = _cutout;
        Card.RenderTransform = Pointer.RenderTransform = _slide;
    }

    internal event Action<int>? Navigate;
    internal event Action? Closed;

    internal void ShowStep(FrameworkElement target, string? version, int index, int total,
        string icon, string title, string detail)
    {
        bool news = version != null;
        var accent = news ? NewsAccent : IntroAccent;
        var rim = news ? NewsRim : IntroRim;
        Next.Background = Icon.Foreground = Label.Foreground = Ring.Stroke = accent;
        Card.BorderBrush = Pointer.Stroke = rim;
        Badge.Background = news ? NewsBadge : IntroBadge;
        Icon.Text = icon;
        Label.Text = news ? $"WHAT’S NEW · {version}" : "QUICK START";
        Count.Text = $"{index + 1} of {total}";
        Heading.Text = title;
        Detail.Text = detail;
        Next.Content = index == total - 1 ? "Done" : "Next   →";
        Back.Content = index == 0 ? "Skip tour" : "Back";
        Dots.Children.Clear();
        // The counter stays visible even when several pending releases exceed the card width.
        for (int i = 0; i < total && total <= 6; i++)
            Dots.Children.Add(new Border
            {
                Width = i == index ? 18 : 6, Height = 6, CornerRadius = new CornerRadius(3),
                Background = i == index ? accent : rim, Opacity = i > index ? .55 : 1,
                Margin = new Thickness(0, 0, 4, 0)
            });

        AutomationProperties.SetName(Card, $"{Label.Text}, {Count.Text}. {title}. {detail}");
        AutomationProperties.SetHelpText(Next, AutomationProperties.GetName(Card));
        _move = Visibility == Visibility.Visible && SystemParameters.ClientAreaAnimation;
        _target = target;
        _last = Rect.Empty;
        Visibility = Visibility.Visible;
        LayoutUpdated -= OnLayout;
        LayoutUpdated += OnLayout;
        UpdateLayout();
        Place();
        Next.Focus();
        if (SystemParameters.ClientAreaAnimation)
            Card.BeginAnimation(OpacityProperty, new DoubleAnimation(.35, 1, Duration) { FillBehavior = FillBehavior.Stop });
        UIElementAutomationPeer.CreatePeerForElement(Card)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal void HideTour()
    {
        LayoutUpdated -= OnLayout;
        _target = null;
        Visibility = Visibility.Collapsed;
        _cutout.BeginAnimation(RectangleGeometry.RectProperty, null);
    }

    private void OnLayout(object? sender, EventArgs e) => Place();

    private Rect BoundsOf(FrameworkElement element) =>
        element.TransformToVisual(this).TransformBounds(new Rect(element.RenderSize));

    private void Place()
    {
        if (_target is not { IsVisible: true } target || ActualWidth < 350 || ActualHeight < 250) return;
        var area = new Rect(RenderSize);
        if (target == MenuSample.Content && MenuAnchor is { } pill)
        {
            var button = BoundsOf(pill);
            var margin = target.Margin;
            double menuLeft = Math.Clamp(button.Right + margin.Right - MenuSample.ActualWidth, 0,
                Math.Max(0, ActualWidth - MenuSample.ActualWidth));
            double top = Math.Clamp(button.Bottom - margin.Top + 4, 0,
                Math.Max(0, ActualHeight - MenuSample.ActualHeight));
            if (Canvas.GetLeft(MenuSample) != menuLeft || Canvas.GetTop(MenuSample) != top)
            {
                Canvas.SetLeft(MenuSample, menuLeft);
                Canvas.SetTop(MenuSample, top);
                return;
            }
        }
        var rect = BoundsOf(target);
        // Highlight the beginning of long lists, leaving room for the card on compact displays.
        if (target != MenuSample.Content && rect.Height > 230 && rect.Width > ActualWidth - 400)
            rect.Height = 100;
        rect.Inflate(5, 5);
        for (var parent = VisualTreeHelper.GetParent(target); parent != null && parent != this;
             parent = VisualTreeHelper.GetParent(parent))
            if (parent is ScrollViewer viewer) rect.Intersect(BoundsOf(viewer));
        rect.Intersect(new Rect(3, 3, ActualWidth - 6, ActualHeight - 6));
        if (rect.IsEmpty) return;
        if (_last == rect && _bounds.Rect == area && _cardSize == Card.RenderSize) return;
        double desiredWidth = target == MenuSample.Content
            ? Math.Clamp(Math.Max(rect.Left, ActualWidth - rect.Right) - 30, 270, 364) : 364;
        if (Card.Width != desiredWidth)
        {
            Card.Width = desiredWidth;
            return;
        }
        _cardSize = Card.RenderSize;
        _bounds.Rect = area;
        _last = rect;
        var old = _cutout.Rect;
        _cutout.BeginAnimation(RectangleGeometry.RectProperty, null);
        _cutout.Rect = rect;
        bool animate = _move && !old.IsEmpty;
        if (animate)
            _cutout.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(old, rect, Duration)
                { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        _move = false;

        const double gap = 15;
        double width = Card.ActualWidth, height = Card.ActualHeight;
        double cx = rect.Left + rect.Width / 2, cy = rect.Top + rect.Height / 2;
        double x = Math.Clamp(cx - width / 2, 12, Math.Max(12, ActualWidth - width - 12));
        double y = Math.Clamp(cy - height / 2, 12, Math.Max(12, ActualHeight - height - 12));
        bool below = ActualHeight - rect.Bottom >= height + gap + 10;
        bool above = rect.Top >= height + gap + 10;
        bool right = ActualWidth - rect.Right >= width + gap + 10;
        bool left = rect.Left >= width + gap + 10;
        if (below || above || !(right || left))
        {
            bool down = below || (!above && cy < ActualHeight / 2);
            y = Math.Clamp(down ? rect.Bottom + gap : rect.Top - height - gap, 8, Math.Max(8, ActualHeight - height - 8));
            double px = Math.Clamp(cx - x, 24, width - 24) + x;
            double py = down ? y + 1 : y + height - 1;
            Arrow(new(px - 10, py), new(px, py + (down ? -11 : 11)), new(px + 10, py));
        }
        else
        {
            x = right ? rect.Right + gap : rect.Left - width - gap;
            double py = Math.Clamp(cy - y, 24, height - 24) + y;
            double px = right ? x + 1 : x + width - 1;
            Arrow(new(px, py - 10), new(px + (right ? -11 : 11), py), new(px, py + 10));
        }
        if (animate)
        {
            // Ease in from the preceding step without sweeping across the whole window.
            Slide(TranslateTransform.XProperty, Canvas.GetLeft(Card) - x);
            Slide(TranslateTransform.YProperty, Canvas.GetTop(Card) - y);
        }
        Canvas.SetLeft(Card, x);
        Canvas.SetTop(Card, y);
    }

    private void Slide(DependencyProperty property, double distance)
    {
        if (!double.IsFinite(distance)) return;
        _slide.BeginAnimation(property, new DoubleAnimation(Math.Clamp(distance, -28, 28), 0, Duration)
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    private void Arrow(Point a, Point b, Point c)
    {
        var shape = new StreamGeometry();
        using (var pen = shape.Open())
        {
            pen.BeginFigure(a, true, false);
            pen.LineTo(b, true, false);
            pen.LineTo(c, true, false);
        }
        Pointer.Data = shape;
    }

    private void OnDismiss(object sender, RoutedEventArgs e) => Closed?.Invoke();
    private void OnNext(object sender, RoutedEventArgs e) => Navigate?.Invoke(1);
    private void OnBack(object sender, RoutedEventArgs e) => Navigate?.Invoke(-1);
    private void OnHighlight(object sender, MouseButtonEventArgs e) => Navigate?.Invoke(1);
}

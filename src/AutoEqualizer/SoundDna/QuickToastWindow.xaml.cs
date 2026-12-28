using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna;

internal enum QuickToastKind { Listening, Thinking, Success, BypassOn, BypassOff, Warning }

/// <summary>
/// Compact bottom-right toast that never steals focus or intercepts mouse clicks.
/// Used by background Quick Voice (Ctrl+Shift+F10) and background A/B bypass (Ctrl+Shift+F9).
/// </summary>
public partial class QuickToastWindow : Window
{
    private static readonly Brush ListeningBg = Frozen(0x45, 0x3F, 0x7A);
    private static readonly Brush ListeningBorder = Frozen(0x8C, 0x8C, 0xFF);
    private static readonly Brush SuccessBg = Frozen(0x34, 0x31, 0x50);
    private static readonly Brush SuccessBorder = Frozen(0x6A, 0x65, 0xA0);
    private static readonly Brush AmberBg = Frozen(0x4A, 0x3B, 0x1E);
    private static readonly Brush AmberBorder = Frozen(0xFF, 0xCF, 0x7A);
    private static readonly Brush AmberInk = Frozen(0xFF, 0xCF, 0x7A);
    private static readonly Brush AccentInk = Frozen(0xB4, 0xB4, 0xFF);
    private static readonly Brush DefaultBorder = Frozen(0x4A, 0x4A, 0x5E);

    private readonly DispatcherTimer _hideTimer;
    private bool _closed;

    public QuickToastWindow()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        _hideTimer.Tick += (_, _) => HideToast();

        SourceInitialized += (_, _) =>
        {
            NativeMethods.SetToolWindow(this);
            NativeMethods.SetNoActivate(this);
            NativeMethods.SetClickThrough(this, true);
        };
        SizeChanged += (_, _) => PlaceBottomRight();
    }

    internal void ShowToast(QuickToastKind kind, string title, string? detail = null, TimeSpan? autoHide = null)
    {
        if (_closed) return;
        _hideTimer.Stop();

        TitleText.Text = title;
        DetailText.Text = detail ?? "";
        DetailText.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;

        MicIcon.Visibility = Visibility.Collapsed;
        SparkleIcon.Visibility = Visibility.Collapsed;
        BadgeText.Visibility = Visibility.Collapsed;
        Badge.BeginAnimation(OpacityProperty, null);
        Badge.Opacity = 1;

        switch (kind)
        {
            case QuickToastKind.Listening:
                MicIcon.Visibility = Visibility.Visible;
                Badge.Background = ListeningBg;
                Card.BorderBrush = ListeningBorder;
                if (SystemParameters.ClientAreaAnimation)
                {
                    Badge.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.45, TimeSpan.FromMilliseconds(650))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                    });
                }
                break;
            case QuickToastKind.Thinking:
                MicIcon.Visibility = Visibility.Visible;
                Badge.Background = SuccessBg;
                Card.BorderBrush = SuccessBorder;
                break;
            case QuickToastKind.Success:
                SparkleIcon.Visibility = Visibility.Visible;
                Badge.Background = SuccessBg;
                Card.BorderBrush = SuccessBorder;
                break;
            case QuickToastKind.BypassOn:
                BadgeText.Text = "A/B";
                BadgeText.Foreground = AmberInk;
                BadgeText.Visibility = Visibility.Visible;
                Badge.Background = AmberBg;
                Card.BorderBrush = AmberBorder;
                break;
            case QuickToastKind.BypassOff:
                BadgeText.Text = "A/B";
                BadgeText.Foreground = AccentInk;
                BadgeText.Visibility = Visibility.Visible;
                Badge.Background = SuccessBg;
                Card.BorderBrush = SuccessBorder;
                break;
            case QuickToastKind.Warning:
                BadgeText.Text = "!";
                BadgeText.Foreground = AmberInk;
                BadgeText.Visibility = Visibility.Visible;
                Badge.Background = AmberBg;
                Card.BorderBrush = DefaultBorder;
                break;
        }

        if (!IsVisible) Show();
        UpdateLayout();
        PlaceBottomRight();

        if (autoHide is { } delay)
        {
            _hideTimer.Interval = delay;
            _hideTimer.Start();
        }
    }

    public void HideToast()
    {
        _hideTimer.Stop();
        Badge.BeginAnimation(OpacityProperty, null);
        if (!_closed && IsVisible) Hide();
    }

    private void PlaceBottomRight()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 6;
        Top = area.Bottom - ActualHeight - 6;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _hideTimer.Stop();
        base.OnClosed(e);
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

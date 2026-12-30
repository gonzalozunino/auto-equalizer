using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AutoEqualizer.Core.Themes;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace AutoEqualizer.Themes;

/// <summary>
/// Applies Listening Room V4.1 visual themes, Light/Dark/System polarity, optional Album Glow cover tinting,
/// and motion preferences to WPF resources without continuous idle GPU loops.
/// </summary>
public static class ThemeManager
{
    private static readonly FontFamily DefaultDisplayFont = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily EditorialDisplayFont = new("Georgia, Cambria, Times New Roman");

    private static ResourceDictionary? _liveTokens;
    private static bool? _lastWpfUiDark;
    private static VisualTheme _theme = VisualTheme.Graphite;
    private static AppearanceMode _appearance = AppearanceMode.System;
    private static bool _albumTint;
    private static MotionMode _motion = MotionMode.Full;
    private static AlbumColorSeed? _seed;

    private static Dispatcher? _systemWatcherDispatcher;
    private static Action? _systemThemeChangedCallback;

    /// <summary>Reads Windows' "Default app mode" preference. Injectable for deterministic UI tests.</summary>
    internal static Func<bool> SystemIsDark { get; set; } = ReadWindowsAppsUseDarkTheme;

    /// <summary>Reads Windows' animation preference. Injectable for deterministic UI tests.</summary>
    internal static Func<bool> SystemAnimationsEnabled { get; set; } = () => SystemParameters.ClientAreaAnimation;

    public static ThemePalette Current { get; private set; } = ThemePalette.Resolve(VisualTheme.Graphite, isDark: true);

    public static MotionTimings CurrentMotion { get; private set; } = MotionTimings.Resolve(MotionMode.Full, systemAnimationsEnabled: true);

    /// <summary>Raised on the UI thread after design tokens or motion settings change.</summary>
    public static event EventHandler? Changed;

    public static bool IsEffectiveDark(AppearanceMode appearance) => appearance switch
    {
        AppearanceMode.Light => false,
        AppearanceMode.Dark => true,
        _ => SystemIsDark(),
    };

    /// <summary>
    /// Ensures the current <see cref="Application"/> carries all <c>Ae*</c> brush and metric resources,
    /// including inside test hosts and screenshot tools that bypass <c>App.xaml</c>.
    /// </summary>
    public static void EnsureResources()
    {
        var app = Application.Current;
        if (app is null) return;
        EnsureLiveDictionary(app);
        if (!_liveTokens!.Contains("AeBgBrush"))
            Populate(_liveTokens, Current);
    }

    /// <summary>Resolves and applies the requested V4.1 theme, polarity, album tint, and motion settings.</summary>
    public static ThemePalette Apply(
        VisualTheme theme,
        AppearanceMode appearance,
        bool albumTint,
        MotionMode motion,
        AlbumColorSeed? seed = null)
    {
        _theme = theme;
        _appearance = appearance;
        _albumTint = albumTint;
        _motion = motion;
        _seed = seed;

        bool isDark = IsEffectiveDark(appearance);
        var palette = ThemePalette.Resolve(theme, isDark, albumTint, seed);
        var timings = MotionTimings.Resolve(motion, SafeSystemAnimationsEnabled());

        var app = Application.Current;
        bool hasLiveResources = app is null || (
            _liveTokens is not null
            && app.Resources.MergedDictionaries.Contains(_liveTokens)
            && _liveTokens.Contains("AeBgBrush")
            && (SystemParameters.HighContrast || (_lastWpfUiDark == isDark && HasMatchingWpfUiTheme(app, isDark))));

        if (Current == palette && CurrentMotion == timings && hasLiveResources)
            return palette;

        Current = palette;
        CurrentMotion = timings;

        if (app is not null)
        {
            SyncWpfUiTheme(app, isDark);
            EnsureLiveDictionary(app);
            Populate(_liveTokens!, palette);
        }

        Changed?.Invoke(null, EventArgs.Empty);
        return palette;
    }

    /// <summary>Re-evaluates system Light/Dark polarity and Windows animation flags using the current preferences.</summary>
    public static ThemePalette Reapply() => Apply(_theme, _appearance, _albumTint, _motion, _seed);

    /// <summary>
    /// Subscribes to Windows theme/animation preference changes so <see cref="AppearanceMode.System"/>
    /// and reduced-motion settings update live while the app runs.
    /// </summary>
    public static void WatchSystemPreferences(Dispatcher dispatcher, Action? onChanged = null)
    {
        StopWatchingSystemPreferences();
        _systemWatcherDispatcher = dispatcher;
        _systemThemeChangedCallback = onChanged;
        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
    }

    public static void StopWatchingSystemPreferences()
    {
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        _systemWatcherDispatcher = null;
        _systemThemeChangedCallback = null;
    }

    /// <summary>
    /// Builds a single static, frozen radial ambient tint brush for Album Glow (zero per-frame GPU rendering).
    /// Returns <see cref="Brushes.Transparent"/> when album tint is off or inactive.
    /// </summary>
    public static Brush CreateAmbientBrush(ThemePalette palette, bool hasTrack)
    {
        if (!palette.HasAlbumTint || !hasTrack || palette.GlowOpacity <= 0.001)
            return Brushes.Transparent;

        var c1 = ToMediaColor(palette.GlowPrimary, palette.GlowOpacity);
        var c2 = ToMediaColor(palette.GlowSecondary, palette.GlowOpacity * 0.45);
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.16, 0.08),
            GradientOrigin = new Point(0.14, 0.06),
            RadiusX = 0.78,
            RadiusY = 0.64,
            GradientStops =
            [
                new GradientStop(c1, 0.0),
                new GradientStop(c2, 0.48),
                new GradientStop(Color.FromArgb(0, c2.R, c2.G, c2.B), 1.0),
            ],
        };
        brush.Freeze();
        return brush;
    }

    public static SolidColorBrush FrozenBrush(RgbColor rgb)
    {
        var b = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
        b.Freeze();
        return b;
    }

    public static SolidColorBrush FrozenBrush(RgbaColor rgba)
    {
        var b = new SolidColorBrush(Color.FromArgb(rgba.A, rgba.R, rgba.G, rgba.B));
        b.Freeze();
        return b;
    }

    public static Color ToMediaColor(RgbColor rgb, double opacity = 1.0) =>
        Color.FromArgb((byte)Math.Clamp(Math.Round(opacity * 255.0), 0, 255), rgb.R, rgb.G, rgb.B);

    public static Color ToMediaColor(RgbaColor rgba) => Color.FromArgb(rgba.A, rgba.R, rgba.G, rgba.B);

    internal static void ResetForTesting()
    {
        StopWatchingSystemPreferences();
        SystemIsDark = ReadWindowsAppsUseDarkTheme;
        SystemAnimationsEnabled = () => SystemParameters.ClientAreaAnimation;
        _lastWpfUiDark = null;
        _liveTokens = null;
        _theme = VisualTheme.Graphite;
        _appearance = AppearanceMode.System;
        _albumTint = false;
        _motion = MotionMode.Full;
        _seed = null;
        Current = ThemePalette.Resolve(VisualTheme.Graphite, isDark: true);
        CurrentMotion = MotionTimings.Resolve(MotionMode.Full, systemAnimationsEnabled: true);
    }

    private static void OnSystemPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility))
            return;
        var dispatcher = _systemWatcherDispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() =>
        {
            Reapply();
            _systemThemeChangedCallback?.Invoke();
        });
    }

    private static void SyncWpfUiTheme(Application app, bool isDark)
    {
        if (SystemParameters.HighContrast) return;
        if (_lastWpfUiDark == isDark && HasMatchingWpfUiTheme(app, isDark)) return;

        var target = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        try
        {
            ApplicationThemeManager.Apply(target, WindowBackdropType.None, updateAccent: false);
            _lastWpfUiDark = isDark;
        }
        catch (Exception)
        {
            // Fallback when running under a minimal test host without full DWM chrome.
            var existing = app.Resources.MergedDictionaries.OfType<ThemesDictionary>().FirstOrDefault();
            if (existing is not null) existing.Theme = target;
            _lastWpfUiDark = isDark;
        }
    }

    private static bool HasMatchingWpfUiTheme(Application app, bool isDark)
    {
        var target = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        if (ApplicationThemeManager.GetAppTheme() == target) return true;
        string expected = isDark ? "Dark.xaml" : "Light.xaml";
        return app.Resources.MergedDictionaries.Any(d =>
            d.Source?.OriginalString.EndsWith(expected, StringComparison.OrdinalIgnoreCase) == true);
    }

    private static void EnsureLiveDictionary(Application app)
    {
        if (_liveTokens is not null && app.Resources.MergedDictionaries.Contains(_liveTokens))
        {
            // Keep our token dictionary last so dynamic lookups always win over WPF-UI defaults.
            int idx = app.Resources.MergedDictionaries.IndexOf(_liveTokens);
            if (idx != app.Resources.MergedDictionaries.Count - 1)
            {
                app.Resources.MergedDictionaries.RemoveAt(idx);
                app.Resources.MergedDictionaries.Add(_liveTokens);
            }
            return;
        }

        _liveTokens = new ResourceDictionary();
        app.Resources.MergedDictionaries.Add(_liveTokens);
    }

    private static void Populate(ResourceDictionary dict, ThemePalette p)
    {
        var bg = FrozenBrush(p.Bg);
        var surface = FrozenBrush(p.Surface);
        var elevated = FrozenBrush(p.Elevated);
        var card = FrozenBrush(p.Card);
        var cardActive = FrozenBrush(p.CardActive);
        var ink = FrozenBrush(p.Ink);
        var muted = FrozenBrush(p.Muted);
        var accent = FrozenBrush(p.Accent);
        var onAccent = FrozenBrush(p.OnAccent);
        var secondary = FrozenBrush(p.Secondary);
        var danger = FrozenBrush(p.Danger);
        var line = FrozenBrush(p.Line);
        var lineStrong = FrozenBrush(p.LineStrong);
        var ctrlBg = FrozenBrush(p.CtrlBg);
        var ctrlHover = FrozenBrush(p.CtrlHover);
        var accentSoft = FrozenBrush(p.AccentSoft);
        var accentSoftHover = FrozenBrush(p.AccentSoftHover);
        var accentBorder = FrozenBrush(p.AccentBorder);
        var gridMajor = FrozenBrush(p.GridMajor);
        var gridMinor = FrozenBrush(p.GridMinor);
        var trackBg = FrozenBrush(p.TrackBg);
        var warnSoft = FrozenBrush(p.WarnSoft);
        var warnBorder = FrozenBrush(p.WarnBorder);
        var warnInk = FrozenBrush(p.WarnInk);

        var curveGradient = new LinearGradientBrush(
            ToMediaColor(p.Accent),
            ToMediaColor(p.Secondary),
            new Point(0, 0),
            new Point(1, 0));
        curveGradient.Freeze();

        dict["AeBgBrush"] = bg;
        dict["AeSurfaceBrush"] = surface;
        dict["AeElevatedBrush"] = elevated;
        dict["AeCardBrush"] = card;
        dict["AeCardActiveBrush"] = cardActive;
        dict["AeInkBrush"] = ink;
        dict["AeMutedBrush"] = muted;
        dict["AeAccentBrush"] = accent;
        dict["AeOnAccentBrush"] = onAccent;
        dict["AeSecondaryBrush"] = secondary;
        dict["AeDangerBrush"] = danger;
        dict["AeLineBrush"] = line;
        dict["AeLineStrongBrush"] = lineStrong;
        dict["AeCtrlBgBrush"] = ctrlBg;
        dict["AeCtrlHoverBrush"] = ctrlHover;
        dict["AeAccentSoftBrush"] = accentSoft;
        dict["AeAccentSoftHoverBrush"] = accentSoftHover;
        dict["AeAccentBorderBrush"] = accentBorder;
        dict["AeGridMajorBrush"] = gridMajor;
        dict["AeGridMinorBrush"] = gridMinor;
        dict["AeTrackBgBrush"] = trackBg;
        dict["AeWarnSoftBrush"] = warnSoft;
        dict["AeWarnBorderBrush"] = warnBorder;
        dict["AeWarnInkBrush"] = warnInk;
        dict["AeCurveGradientBrush"] = curveGradient;

        dict["AeCardRadius"] = new CornerRadius(p.CardRadius);
        dict["AeIconRadius"] = new CornerRadius(p.IconRadius);
        dict["AePillRadius"] = new CornerRadius(Math.Min(p.PillRadius, 14));
        dict["AeDisplayFont"] = p.UseEditorialDisplayFont ? EditorialDisplayFont : DefaultDisplayFont;

        // Bridge legacy keys so existing XAML controls pick up the active theme seamlessly.
        dict["CardBg"] = surface;
        dict["CardBorder"] = line;
        dict["Muted"] = muted;
        dict["Hint"] = muted;
        dict["Amber"] = warnInk;
        dict["EqGradient"] = curveGradient;
    }

    private static bool SafeSystemAnimationsEnabled()
    {
        try
        {
            return SystemAnimationsEnabled();
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static bool ReadWindowsAppsUseDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int light)
                return light == 0;
        }
        catch (Exception)
        {
            // Fall back to dark mode when registry access is unavailable.
        }
        return true;
    }
}

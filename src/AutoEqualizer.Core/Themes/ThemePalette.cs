namespace AutoEqualizer.Core.Themes;

/// <summary>Perceptual OKLCH ↔ sRGB conversion helpers for accessible dynamic album tinting.</summary>
public static class Oklch
{
    public static RgbColor ToRgb(double l, double c, double hueDegrees)
    {
        double rad = hueDegrees * (Math.PI / 180.0);
        double a = c * Math.Cos(rad);
        double b = c * Math.Sin(rad);

        double l_ = l + 0.3963377774 * a + 0.2158037573 * b;
        double m_ = l - 0.1055613458 * a - 0.0638541728 * b;
        double s_ = l - 0.0894841775 * a - 1.2914855480 * b;

        double lc = l_ * l_ * l_;
        double mc = m_ * m_ * m_;
        double sc = s_ * s_ * s_;

        double r = +4.0767416621 * lc - 3.3077115913 * mc + 0.2309699292 * sc;
        double g = -1.2684380046 * lc + 2.6097574011 * mc - 0.3413193965 * sc;
        double bl = -0.0041960863 * lc - 0.7034186147 * mc + 1.7076147010 * sc;

        return new RgbColor(EncodeSrgb(r), EncodeSrgb(g), EncodeSrgb(bl));
    }

    public static (double L, double C, double H) FromRgb(RgbColor rgb)
    {
        double r = Linearize(rgb.R);
        double g = Linearize(rgb.G);
        double b = Linearize(rgb.B);

        double l = 0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b;
        double m = 0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b;
        double s = 0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b;

        double l_ = Math.Cbrt(l);
        double m_ = Math.Cbrt(m);
        double s_ = Math.Cbrt(s);

        double okL = 0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_;
        double okA = 1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_;
        double okB = 0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_;

        double c = Math.Sqrt(okA * okA + okB * okB);
        double h = Math.Atan2(okB, okA) * (180.0 / Math.PI);
        if (h < 0) h += 360.0;
        return (okL, c, h);
    }

    internal static double Linearize(byte channel)
    {
        double c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static byte EncodeSrgb(double u)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        double s = u <= 0.0031308 ? 12.92 * u : 1.055 * Math.Pow(u, 1.0 / 2.4) - 0.055;
        return (byte)Math.Clamp(Math.Round(s * 255.0), 0, 255);
    }
}

/// <summary>WCAG 2.1 contrast calculations and accessible OKLCH solver.</summary>
public static class ColorContrast
{
    public static double RelativeLuminance(RgbColor rgb)
    {
        static double Lin(byte c)
        {
            double u = c / 255.0;
            return u <= 0.03928 ? u / 12.92 : Math.Pow((u + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(rgb.R) + 0.7152 * Lin(rgb.G) + 0.0722 * Lin(rgb.B);
    }

    public static double Ratio(RgbColor a, RgbColor b)
    {
        double l1 = RelativeLuminance(a);
        double l2 = RelativeLuminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    /// <summary>
    /// Adjusts OKLCH lightness (and gently reduces chroma near gamut extremes if needed) until contrast
    /// meets <paramref name="minRatio"/> against both <paramref name="surface"/> and <paramref name="bg"/>.
    /// </summary>
    public static RgbColor SolveOklch(double initL, double chroma, double hue, RgbColor surface, RgbColor bg, double minRatio, bool lighten)
    {
        double l = initL;
        double c = chroma;
        for (int i = 0; i < 60; i++)
        {
            var candidate = Oklch.ToRgb(l, c, hue);
            if (Ratio(candidate, surface) >= minRatio && Ratio(candidate, bg) >= minRatio)
                return candidate;
            l = lighten ? Math.Min(0.97, l + 0.015) : Math.Max(0.14, l - 0.015);
            if ((lighten && l >= 0.94) || (!lighten && l <= 0.20))
                c = Math.Max(0.0, c * 0.92);
        }
        return Oklch.ToRgb(l, c, hue);
    }
}

/// <summary>Complete Listening Room V4.1 color, radius, and typography token set.</summary>
public sealed record ThemePalette(
    VisualTheme Theme,
    bool IsDark,
    bool HasAlbumTint,
    RgbColor Bg,
    RgbColor Surface,
    RgbColor Elevated,
    RgbColor Card,
    RgbaColor CardActive,
    RgbColor Ink,
    RgbColor Muted,
    RgbColor Accent,
    RgbColor OnAccent,
    RgbColor Secondary,
    RgbColor Danger,
    RgbaColor Line,
    RgbaColor LineStrong,
    RgbaColor CtrlBg,
    RgbaColor CtrlHover,
    RgbaColor AccentSoft,
    RgbaColor AccentSoftHover,
    RgbaColor AccentBorder,
    RgbaColor GridMajor,
    RgbaColor GridMinor,
    RgbaColor TrackBg,
    RgbaColor WarnSoft,
    RgbaColor WarnBorder,
    RgbColor WarnInk,
    RgbColor GlowPrimary,
    RgbColor GlowSecondary,
    double GlowOpacity,
    double WindowRadius,
    double CardRadius,
    double PillRadius,
    double IconRadius,
    bool UseEditorialDisplayFont)
{
    private static readonly RgbColor DarkOnAccentCandidate = RgbColor.FromHex("#0B0E13");
    private static readonly RgbColor LightOnAccentCandidate = RgbColor.FromHex("#FFFFFF");

    /// <summary>Resolves all V4.1 tokens for the requested theme, polarity, and optional album cover seed.</summary>
    public static ThemePalette Resolve(VisualTheme theme, bool isDark, bool albumTint = false, AlbumColorSeed? seed = null)
    {
        var palette = Base(theme, isDark);
        if (!albumTint || seed is null) return palette;

        var s = seed.Value;
        bool isNeutral = s.IsNeutral || s.Chroma < AlbumColorSeed.NeutralChromaThreshold;
        double activeC = isNeutral ? 0.015 : Math.Min(AlbumColorSeed.MaxChroma, s.Chroma);
        double secHue = (s.Hue + 36.0) % 360.0;

        RgbColor bg = palette.Bg;
        RgbColor surface = palette.Surface;
        RgbColor elevated = palette.Elevated;
        RgbColor card = palette.Card;
        RgbColor muted = palette.Muted;

        if (theme == VisualTheme.Graphite)
        {
            double bgC = isNeutral ? 0.004 : (isDark ? 0.022 : 0.012);
            bg = Oklch.ToRgb(isDark ? 0.145 : 0.962, bgC, s.Hue);
            surface = Oklch.ToRgb(isDark ? 0.188 : 0.992, bgC * 0.9, s.Hue);
            elevated = Oklch.ToRgb(isDark ? 0.228 : 0.936, bgC * 1.1, s.Hue);
            card = surface;
            muted = ColorContrast.SolveOklch(isDark ? 0.74 : 0.44, isNeutral ? 0.006 : 0.024, s.Hue, surface, bg, 5.2, isDark);
        }

        RgbColor accent = isNeutral
            ? (isDark ? RgbColor.FromHex("#A5B8D0") : RgbColor.FromHex("#314B68"))
            : ColorContrast.SolveOklch(isDark ? 0.76 : 0.46, activeC, s.Hue, surface, bg, 4.9, isDark);

        RgbColor secondary = isNeutral
            ? (isDark ? RgbColor.FromHex("#88C9C0") : RgbColor.FromHex("#1E6660"))
            : ColorContrast.SolveOklch(isDark ? 0.78 : 0.45, Math.Min(0.13, activeC * 0.9), secHue, surface, bg, 4.8, isDark);

        RgbColor onAccent = ColorContrast.Ratio(DarkOnAccentCandidate, accent) >= 4.5
            ? DarkOnAccentCandidate
            : LightOnAccentCandidate;

        RgbColor glowPrimary = isNeutral
            ? (isDark ? RgbColor.FromHex("#586B85") : RgbColor.FromHex("#94A3B8"))
            : Oklch.ToRgb(isDark ? 0.55 : 0.74, Math.Min(0.17, activeC * 1.15), s.Hue);

        RgbColor glowSecondary = isNeutral
            ? (isDark ? RgbColor.FromHex("#3F5266") : RgbColor.FromHex("#CBD5E1"))
            : Oklch.ToRgb(isDark ? 0.50 : 0.78, Math.Min(0.14, activeC), secHue);

        double glowOpacity = theme == VisualTheme.Graphite
            ? (isDark ? 0.24 : 0.14)
            : (isDark ? 0.14 : 0.08);

        return palette with
        {
            HasAlbumTint = true,
            Bg = bg,
            Surface = surface,
            Elevated = elevated,
            Card = card,
            CardActive = accent.WithOpacity(isDark ? 0.16 : 0.10),
            Muted = muted,
            Accent = accent,
            OnAccent = onAccent,
            Secondary = secondary,
            AccentSoft = accent.WithOpacity(0.14),
            AccentSoftHover = accent.WithOpacity(0.22),
            AccentBorder = accent.WithOpacity(0.45),
            GlowPrimary = glowPrimary,
            GlowSecondary = glowSecondary,
            GlowOpacity = glowOpacity,
        };
    }

    private static ThemePalette Base(VisualTheme theme, bool isDark) => (theme, isDark) switch
    {
        (VisualTheme.Graphite, true) => Make(
            VisualTheme.Graphite, true,
            bg: "#101319", surface: "#171B24", elevated: "#1E2430", card: "#161B23", cardActive: "#FF1A2637",
            ink: "#F1F5FB", muted: "#A3B0C2", accent: "#67B8F7", onAccent: "#091522", secondary: "#4FD1B5", danger: "#F88A80",
            line: "#1FFFFFFF", lineStrong: "#3DFFFFFF", ctrlBg: "#0DFFFFFF", ctrlHover: "#1AFFFFFF",
            gridMajor: "#42FFFFFF", gridMinor: "#14FFFFFF", trackBg: "#21FFFFFF",
            warnSoft: "#29F59E0B", warnBorder: "#8CF59E0B", warnInk: "#FCD34D",
            winR: 16, cardR: 12, pillR: 999, iconR: 9, editorial: false),

        (VisualTheme.Graphite, false) => Make(
            VisualTheme.Graphite, false,
            bg: "#F3F6FA", surface: "#FFFFFF", elevated: "#EAEFF6", card: "#FFFFFF", cardActive: "#FFE9F3FE",
            ink: "#101826", muted: "#4B596D", accent: "#1358A6", onAccent: "#FFFFFF", secondary: "#0F766E", danger: "#B42318",
            line: "#21101826", lineStrong: "#45101826", ctrlBg: "#0C101826", ctrlHover: "#17101826",
            gridMajor: "#47101826", gridMinor: "#1A101826", trackBg: "#1F101826",
            warnSoft: "#1CD97706", warnBorder: "#75D97706", warnInk: "#92400E",
            winR: 16, cardR: 12, pillR: 999, iconR: 9, editorial: false),

        (VisualTheme.WarmSilver, true) => Make(
            VisualTheme.WarmSilver, true,
            bg: "#141717", surface: "#1C2020", elevated: "#242929", card: "#1B1F1F", cardActive: "#FF172C2A",
            ink: "#F2F3EE", muted: "#A5B0AC", accent: "#54C5B6", onAccent: "#071B19", secondary: "#E5A95C", danger: "#F88A80",
            line: "#1FF2F3EE", lineStrong: "#3DF2F3EE", ctrlBg: "#0DF2F3EE", ctrlHover: "#1AF2F3EE",
            gridMajor: "#42F2F3EE", gridMinor: "#14F2F3EE", trackBg: "#21F2F3EE",
            warnSoft: "#29F59E0B", warnBorder: "#85F59E0B", warnInk: "#FCD34D",
            winR: 14, cardR: 10, pillR: 10, iconR: 8, editorial: false),

        (VisualTheme.WarmSilver, false) => Make(
            VisualTheme.WarmSilver, false,
            bg: "#F3F1EC", surface: "#FAF9F5", elevated: "#E9E6DE", card: "#FAF9F5", cardActive: "#FFE5F2F0",
            ink: "#1C2221", muted: "#505957", accent: "#115E59", onAccent: "#FFFFFF", secondary: "#245B7A", danger: "#B42318",
            line: "#211C2221", lineStrong: "#451C2221", ctrlBg: "#0C1C2221", ctrlHover: "#171C2221",
            gridMajor: "#471C2221", gridMinor: "#1A1C2221", trackBg: "#1F1C2221",
            warnSoft: "#1AB45309", warnBorder: "#6BB45309", warnInk: "#8A3B08",
            winR: 14, cardR: 10, pillR: 10, iconR: 8, editorial: false),

        (VisualTheme.Pressing, true) => Make(
            VisualTheme.Pressing, true,
            bg: "#151210", surface: "#1D1916", elevated: "#26211D", card: "#1B1714", cardActive: "#FF261A16",
            ink: "#F4EFE6", muted: "#AFA598", accent: "#F47A5D", onAccent: "#1A0B07", secondary: "#76C9B7", danger: "#FF9B8F",
            line: "#24F4EFE6", lineStrong: "#47F4EFE6", ctrlBg: "#0DF4EFE6", ctrlHover: "#1CF4EFE6",
            gridMajor: "#47F4EFE6", gridMinor: "#1AF4EFE6", trackBg: "#21F4EFE6",
            warnSoft: "#29EAB308", warnBorder: "#8CEAB308", warnInk: "#FDE047",
            winR: 12, cardR: 6, pillR: 6, iconR: 6, editorial: true),

        (VisualTheme.Pressing, false) => Make(
            VisualTheme.Pressing, false,
            bg: "#F6F1E7", surface: "#FBF8F1", elevated: "#ECE5D6", card: "#FBF8F1", cardActive: "#FFFBF1EC",
            ink: "#171412", muted: "#595149", accent: "#BA381C", onAccent: "#FFFFFF", secondary: "#216255", danger: "#991B1B",
            line: "#24171412", lineStrong: "#47171412", ctrlBg: "#0C171412", ctrlHover: "#17171412",
            gridMajor: "#47171412", gridMinor: "#1A171412", trackBg: "#1F171412",
            warnSoft: "#1AB45309", warnBorder: "#6BB45309", warnInk: "#8A3B08",
            winR: 12, cardR: 6, pillR: 6, iconR: 6, editorial: true),

        _ => Base(VisualTheme.Graphite, isDark),
    };

    private static ThemePalette Make(
        VisualTheme theme, bool isDark,
        string bg, string surface, string elevated, string card, string cardActive,
        string ink, string muted, string accent, string onAccent, string secondary, string danger,
        string line, string lineStrong, string ctrlBg, string ctrlHover,
        string gridMajor, string gridMinor, string trackBg,
        string warnSoft, string warnBorder, string warnInk,
        double winR, double cardR, double pillR, double iconR, bool editorial)
    {
        var acc = RgbColor.FromHex(accent);
        return new ThemePalette(
            Theme: theme,
            IsDark: isDark,
            HasAlbumTint: false,
            Bg: RgbColor.FromHex(bg),
            Surface: RgbColor.FromHex(surface),
            Elevated: RgbColor.FromHex(elevated),
            Card: RgbColor.FromHex(card),
            CardActive: RgbaColor.FromHex(cardActive),
            Ink: RgbColor.FromHex(ink),
            Muted: RgbColor.FromHex(muted),
            Accent: acc,
            OnAccent: RgbColor.FromHex(onAccent),
            Secondary: RgbColor.FromHex(secondary),
            Danger: RgbColor.FromHex(danger),
            Line: RgbaColor.FromHex(line),
            LineStrong: RgbaColor.FromHex(lineStrong),
            CtrlBg: RgbaColor.FromHex(ctrlBg),
            CtrlHover: RgbaColor.FromHex(ctrlHover),
            AccentSoft: acc.WithOpacity(0.14),
            AccentSoftHover: acc.WithOpacity(0.22),
            AccentBorder: acc.WithOpacity(0.45),
            GridMajor: RgbaColor.FromHex(gridMajor),
            GridMinor: RgbaColor.FromHex(gridMinor),
            TrackBg: RgbaColor.FromHex(trackBg),
            WarnSoft: RgbaColor.FromHex(warnSoft),
            WarnBorder: RgbaColor.FromHex(warnBorder),
            WarnInk: RgbColor.FromHex(warnInk),
            GlowPrimary: RgbColor.FromHex(bg),
            GlowSecondary: RgbColor.FromHex(bg),
            GlowOpacity: 0.0,
            WindowRadius: winR,
            CardRadius: cardR,
            PillRadius: pillR,
            IconRadius: iconR,
            UseEditorialDisplayFont: editorial);
    }
}

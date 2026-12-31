using AutoEqualizer.Core.Themes;
using Xunit;

namespace AutoEqualizer.Core.Tests.Themes;

public class ThemePaletteTests
{
    [Theory]
    [InlineData(VisualTheme.Graphite, true, "#101319", "#171B24", "#67B8F7")]
    [InlineData(VisualTheme.Graphite, false, "#F3F6FA", "#FFFFFF", "#1358A6")]
    [InlineData(VisualTheme.WarmSilver, true, "#141717", "#1C2020", "#54C5B6")]
    [InlineData(VisualTheme.WarmSilver, false, "#F3F1EC", "#FAF9F5", "#115E59")]
    [InlineData(VisualTheme.Pressing, true, "#151210", "#1D1916", "#F47A5D")]
    [InlineData(VisualTheme.Pressing, false, "#F6F1E7", "#FBF8F1", "#BA381C")]
    public void Base_palettes_match_handoff_tokens(VisualTheme theme, bool isDark, string bg, string surface, string accent)
    {
        var p = ThemePalette.Resolve(theme, isDark, albumTint: false);
        Assert.Equal(bg, p.Bg.ToHex());
        Assert.Equal(surface, p.Surface.ToHex());
        Assert.Equal(accent, p.Accent.ToHex());
        Assert.False(p.HasAlbumTint);
        Assert.Equal(0.0, p.GlowOpacity);
    }

    [Fact]
    public void Every_theme_appearance_and_album_hue_exceeds_wcag_aa_contrast()
    {
        var seeds = new List<AlbumColorSeed?> { null, AlbumColorSeed.Neutral };
        for (int hue = 0; hue < 360; hue += 10)
        {
            seeds.Add(new AlbumColorSeed(hue, 0.08, false));
            seeds.Add(new AlbumColorSeed(hue, 0.15, false));
        }

        foreach (var theme in Enum.GetValues<VisualTheme>())
        foreach (var isDark in new[] { true, false })
        foreach (var tint in new[] { false, true })
        foreach (var seed in seeds)
        {
            var p = ThemePalette.Resolve(theme, isDark, tint, seed);
            var tag = $"{theme}/dark={isDark}/tint={tint}/seed={seed}";

            Assert.True(ColorContrast.Ratio(p.Ink, p.Bg) >= 4.5, $"{tag}: Ink on Bg");
            Assert.True(ColorContrast.Ratio(p.Ink, p.Surface) >= 4.5, $"{tag}: Ink on Surface");
            Assert.True(ColorContrast.Ratio(p.Muted, p.Bg) >= 4.5, $"{tag}: Muted on Bg");
            Assert.True(ColorContrast.Ratio(p.Muted, p.Surface) >= 4.5, $"{tag}: Muted on Surface");
            Assert.True(ColorContrast.Ratio(p.Accent, p.Bg) >= 4.5, $"{tag}: Accent on Bg");
            Assert.True(ColorContrast.Ratio(p.Accent, p.Surface) >= 4.5, $"{tag}: Accent on Surface");
            Assert.True(ColorContrast.Ratio(p.Secondary, p.Surface) >= 4.5, $"{tag}: Secondary on Surface");
            Assert.True(ColorContrast.Ratio(p.OnAccent, p.Accent) >= 4.5, $"{tag}: OnAccent on Accent");
            Assert.True(ColorContrast.Ratio(p.WarnInk, p.Surface) >= 4.5, $"{tag}: WarnInk on Surface");
            Assert.True(ColorContrast.Ratio(p.Danger, p.Surface) >= 4.5, $"{tag}: Danger on Surface");
        }
    }

    [Theory]
    [InlineData(0.3)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    [InlineData(1)]
    public void Overlay_text_is_readable_over_any_window(double opacity)
    {
        var seeds = new List<AlbumColorSeed?> { null, AlbumColorSeed.Neutral };
        for (int hue = 0; hue < 360; hue += 10) seeds.Add(new AlbumColorSeed(hue, 0.15, false));
        var solid = 1 - (1 - opacity) * (1 - OverlayText.Backing(opacity));

        foreach (var theme in Enum.GetValues<VisualTheme>())
        foreach (var isDark in new[] { true, false })
        foreach (var seed in seeds)
        foreach (byte behind in new byte[] { 0, 255 })
        {
            var p = ThemePalette.Resolve(theme, isDark, seed is not null, seed);
            byte Over(byte c) => (byte)Math.Round(c * solid + behind * (1 - solid));
            var seen = new RgbColor(Over(p.Surface.R), Over(p.Surface.G), Over(p.Surface.B));
            foreach (var (name, color) in new[] { ("Ink", p.Ink), ("Muted", p.Muted), ("Accent", p.Accent), ("WarnInk", p.WarnInk) })
                Assert.True(ColorContrast.Ratio(color, seen) >= 4.5,
                    $"{theme}/dark={isDark}/seed={seed}/behind={behind}: {name} {ColorContrast.Ratio(color, seen):0.00}");
        }
    }

    [Fact]
    public void Album_tint_off_ignores_cover_seed()
    {
        var vivid = new AlbumColorSeed(312, 0.15, false);
        var plain = ThemePalette.Resolve(VisualTheme.Graphite, isDark: true, albumTint: false, seed: null);
        var withSeedOff = ThemePalette.Resolve(VisualTheme.Graphite, isDark: true, albumTint: false, seed: vivid);
        Assert.Equal(plain, withSeedOff);
    }

    [Fact]
    public void Album_tint_on_tints_graphite_surfaces_and_enables_static_glow()
    {
        var gold = new AlbumColorSeed(42, 0.14, false);
        var plain = ThemePalette.Resolve(VisualTheme.Graphite, isDark: true, albumTint: false);
        var tinted = ThemePalette.Resolve(VisualTheme.Graphite, isDark: true, albumTint: true, seed: gold);

        Assert.True(tinted.HasAlbumTint);
        Assert.True(tinted.GlowOpacity > 0);
        Assert.NotEqual(plain.Accent, tinted.Accent);
        Assert.NotEqual(plain.Bg, tinted.Bg);
    }

    [Fact]
    public void Album_color_seed_extracts_dominant_chromatic_hue_and_clamps_chroma()
    {
        // Solid rich crimson cover (BGRA: B=40, G=35, R=215, A=255)
        var bgra = SolidBgra(32, 32, r: 215, g: 35, b: 40, a: 255);
        var seed = AlbumColorSeed.Extract(bgra, 32, 32);

        Assert.False(seed.IsNeutral);
        Assert.InRange(seed.Chroma, AlbumColorSeed.NeutralChromaThreshold, AlbumColorSeed.MaxChroma);
        // Red/crimson sits near 20°–35° in OKLCH.
        Assert.InRange(seed.Hue, 10, 45);
    }

    [Fact]
    public void Album_color_seed_treats_grayscale_and_empty_images_as_neutral()
    {
        Assert.True(AlbumColorSeed.Extract([], 0, 0).IsNeutral);
        Assert.True(AlbumColorSeed.Extract(SolidBgra(16, 16, 128, 128, 128, 255), 16, 16).IsNeutral);
        Assert.True(AlbumColorSeed.Extract(SolidBgra(16, 16, 12, 12, 12, 255), 16, 16).IsNeutral);
        Assert.True(AlbumColorSeed.Extract(SolidBgra(16, 16, 250, 250, 250, 255), 16, 16).IsNeutral);
        Assert.True(AlbumColorSeed.Extract(SolidBgra(16, 16, 220, 40, 40, 0), 16, 16).IsNeutral);
    }

    [Fact]
    public void Motion_timings_respect_user_and_windows_animation_settings()
    {
        var full = MotionTimings.Resolve(MotionMode.Full, systemAnimationsEnabled: true);
        Assert.Equal(200, full.SurfaceMs);
        Assert.Equal(140, full.ControlMs);
        Assert.Equal(340, full.LoungeChromeMs);
        Assert.True(full.AllowsLiveVisualizer);
        Assert.True(full.AllowsCurveTransitions);

        var sysOff = MotionTimings.Resolve(MotionMode.Full, systemAnimationsEnabled: false);
        Assert.Equal(MotionMode.Reduced, sysOff.EffectiveMode);
        Assert.Equal(100, sysOff.SurfaceMs);
        Assert.False(sysOff.AllowsLiveVisualizer);

        var off = MotionTimings.Resolve(MotionMode.Off, systemAnimationsEnabled: true);
        Assert.Equal(0, off.SurfaceMs);
        Assert.Equal(0, off.ControlMs);
        Assert.False(off.AllowsLiveVisualizer);
        Assert.False(off.AllowsCurveTransitions);
    }

    [Fact]
    public void Theme_enums_serialize_as_names_and_fall_back_on_unknown_values()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new ThemeSettingsSample(
            VisualTheme.WarmSilver, AppearanceMode.Light, MotionMode.Reduced));
        Assert.Contains("\"WarmSilver\"", json);
        Assert.Contains("\"Light\"", json);
        Assert.Contains("\"Reduced\"", json);

        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<ThemeSettingsSample>(json)!;
        Assert.Equal(VisualTheme.WarmSilver, roundTrip.Theme);
        Assert.Equal(AppearanceMode.Light, roundTrip.Appearance);
        Assert.Equal(MotionMode.Reduced, roundTrip.Motion);

        // Unknown strings from a newer version or manual edit must fall back cleanly instead of throwing.
        var unknown = System.Text.Json.JsonSerializer.Deserialize<ThemeSettingsSample>(
            """{"Theme":"FutureTheme","Appearance":"AutoSolar","Motion":"Hyper"}""")!;
        Assert.Equal(VisualTheme.Graphite, unknown.Theme);
        Assert.Equal(AppearanceMode.System, unknown.Appearance);
        Assert.Equal(MotionMode.Full, unknown.Motion);

        // Numeric enum values remain accepted too.
        var numeric = System.Text.Json.JsonSerializer.Deserialize<ThemeSettingsSample>(
            """{"Theme":2,"Appearance":2,"Motion":2}""")!;
        Assert.Equal(VisualTheme.Pressing, numeric.Theme);
        Assert.Equal(AppearanceMode.Dark, numeric.Appearance);
        Assert.Equal(MotionMode.Off, numeric.Motion);
    }

    private sealed record ThemeSettingsSample(VisualTheme Theme, AppearanceMode Appearance, MotionMode Motion);

    private static byte[] SolidBgra(int w, int h, byte r, byte g, byte b, byte a)
    {
        var bytes = new byte[w * h * 4];
        for (int i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = b;
            bytes[i + 1] = g;
            bytes[i + 2] = r;
            bytes[i + 3] = a;
        }
        return bytes;
    }
}

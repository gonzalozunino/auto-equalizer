"""Makes app.ico and the MSIX logo images. Run: python store/make-assets.py

Large sizes are scaled from icon-1024.png (exported from icon.svg). Small ones are drawn again
with bars on whole pixels, so they stay sharp in the taskbar and title bar.
"""
from pathlib import Path
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parent
master = Image.open(root / "icon-1024.png").convert("RGBA")

BARS = [("#5CCBFF", 0.52), ("#78A8FF", 0.80), ("#9A8CFF", 0.62), ("#C274FF", 1.0), ("#F06CD8", 0.70)]
TOP, BOTTOM = (0x2B, 0x29, 0x50), (0x14, 0x13, 0x1F)
# Icon size: (bar width, gap, tallest bar), in pixels.
SMALL = {16: (2, 1, 12), 20: (2, 1, 14), 24: (2, 2, 16), 32: (4, 1, 22), 40: (4, 2, 26), 44: (4, 3, 28), 48: (4, 3, 32)}


def small_icon(size):
    bar, gap, tallest = SMALL[size]
    ss = 8  # Supersampling, for smooth corners.
    big = size * ss
    icon = Image.new("RGBA", (big, big))
    draw = ImageDraw.Draw(icon)
    for y in range(big):
        t = y / (big - 1)
        draw.line([(0, y), (big, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)) + (255,))
    mask = Image.new("L", (big, big))
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, big - 1, big - 1], big * 0.2, fill=255)
    icon.putalpha(mask)
    left = (size - (5 * bar + 4 * gap)) // 2
    base = (size + tallest) // 2
    for i, (color, height) in enumerate(BARS):
        x, top = left + i * (bar + gap), base - round(tallest * height)
        draw.rounded_rectangle([x * ss, top * ss, (x + bar) * ss - 1, base * ss - 1], bar * ss / 2, fill=color)
    return icon.resize((size, size), Image.BOX)


def icon_at(size):
    return small_icon(size) if size in SMALL else master.resize((size, size), Image.LANCZOS)


def tile(w, h, fill):
    """The icon centred on a transparent canvas, its height `fill` of the canvas height."""
    canvas = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    side = round(min(w, h) * fill)
    canvas.alpha_composite(icon_at(side), ((w - side) // 2, (h - side) // 2))
    return canvas


sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [icon_at(s) for s in sizes]
images[-1].save(root.parent / "src/AutoEqualizer/Assets/app.ico", sizes=[(s, s) for s in sizes], append_images=images[:-1])

out = root / "Assets"
out.mkdir(exist_ok=True)
# The square logos fill the whole image: the Store shows them as they are, so any margin makes the icon look small.
specs = {"Square44x44Logo": (44, 44, 1.0), "Square150x150Logo": (150, 150, 1.0), "Wide310x150Logo": (310, 150, 0.8),
         "StoreLogo": (50, 50, 1.0), "SplashScreen": (620, 300, 0.5)}
for name, (w, h, fill) in specs.items():
    for scale in (100, 200):
        tile(w * scale // 100, h * scale // 100, fill).save(out / f"{name}.scale-{scale}.png")
    # Unqualified copy, which the manifest names; resources.pri picks the best scale at run time.
    tile(w * 2, h * 2, fill).save(out / f"{name}.png")
# Taskbar and Start list sizes, drawn without a plate.
for size in (16, 24, 32, 48, 256):
    tile(size, size, 1.0).save(out / f"Square44x44Logo.targetsize-{size}_altform-unplated.png")
# Upload in Partner Center: Store listing > Store logos > 1:1 App tile icon.
tile(300, 300, 1.0).save(root / "store-tile-300x300.png")

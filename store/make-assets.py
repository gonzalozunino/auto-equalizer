"""Makes the MSIX logo images from the app icon. Run: python store/make-assets.py"""
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parent
ico = Image.open(root.parent / "src/AutoEqualizer/Assets/app.ico")
ico.size = (256, 256)
ico.load()
icon = ico.convert("RGBA")

def tile(w, h, fill):
    """The icon centred on a transparent canvas, its height `fill` of the canvas height."""
    canvas = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    side = round(min(w, h) * fill)
    canvas.alpha_composite(icon.resize((side, side), Image.LANCZOS), ((w - side) // 2, (h - side) // 2))
    return canvas

out = root / "Assets"
out.mkdir(exist_ok=True)
specs = {"Square44x44Logo": (44, 44, 1.0), "Square150x150Logo": (150, 150, 0.66), "Wide310x150Logo": (310, 150, 0.66),
         "StoreLogo": (50, 50, 1.0), "SplashScreen": (620, 300, 0.5)}
for name, (w, h, fill) in specs.items():
    for scale in (100, 200):
        tile(w * scale // 100, h * scale // 100, fill).save(out / f"{name}.scale-{scale}.png")
    # Unqualified copy, which the manifest names; resources.pri picks the best scale at run time.
    tile(w * 2, h * 2, fill).save(out / f"{name}.png")
# Taskbar and Start list sizes, drawn without a plate.
for size in (16, 24, 32, 48, 256):
    tile(size, size, 1.0).save(out / f"Square44x44Logo.targetsize-{size}_altform-unplated.png")

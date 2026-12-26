"""Generate the DualSense Screenshot application icon (run with Pillow installed)."""
from pathlib import Path

from PIL import Image, ImageDraw

S = 1024
TRANSPARENT = (0, 0, 0, 0)
WHITE = (255, 255, 255, 255)
DARK = (15, 23, 42, 255)
SKY = (56, 189, 248, 255)

# Gradient backdrop.
gradient = Image.new("RGBA", (S, S), TRANSPARENT)
pixels = gradient.load()
for y in range(S):
    for x in range(S):
        t = (x + y) / (2 * (S - 1))
        r = int(52 + (14 - 52) * t)
        g = int(211 + (165 - 211) * t)
        b = int(153 + (233 - 153) * t)
        pixels[x, y] = (r, g, b, 255)

mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle((64, 64, 960, 960), radius=224, fill=255)
icon = Image.new("RGBA", (S, S), TRANSPARENT)
icon.paste(gradient, (0, 0), mask)

draw = ImageDraw.Draw(icon)

# Camera bump and body.
draw.rounded_rectangle((348, 244, 676, 420), radius=70, fill=WHITE)
draw.rounded_rectangle((196, 326, 828, 760), radius=86, fill=WHITE)

# Lens assembly.
draw.ellipse((362, 396, 662, 696), fill=DARK)
draw.ellipse((392, 426, 632, 666), fill=SKY)
draw.ellipse((438, 472, 586, 620), fill=DARK)
draw.ellipse((466, 500, 558, 592), fill=SKY)
draw.ellipse((482, 516, 516, 550), fill=WHITE)

# Flash / status dot.
draw.ellipse((700, 402, 760, 462), fill=(224, 242, 254, 255))

sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
out = Path(__file__).resolve().parent.parent / "src" / "DualSenseScreenshot" / "app.ico"
out.parent.mkdir(parents=True, exist_ok=True)
icon.save(out, format="ICO", sizes=[(size, size) for size in sizes])
icon.resize((256, 256), Image.Resampling.LANCZOS).save(out.with_suffix(".png"))
print(f"Wrote {out}")

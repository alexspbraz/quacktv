"""Draws the 320x180 Android TV launcher banner. Run from the repo root."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

S = 4
YELLOW = (255, 200, 61)
im = Image.new("RGB", (320 * S, 180 * S), (14, 17, 22))
d = ImageDraw.Draw(im)
d.rounded_rectangle([34 * S, 58 * S, 106 * S, 128 * S], radius=10 * S, outline=YELLOW, width=6 * S)
d.line([(50 * S, 38 * S), (70 * S, 58 * S), (90 * S, 38 * S)], fill=YELLOW, width=6 * S)
d.polygon([(58 * S, 74 * S), (88 * S, 93 * S), (58 * S, 112 * S)], fill=YELLOW)
font = ImageFont.truetype("C:/Windows/Fonts/segoeuib.ttf", 36 * S)
d.text((124 * S, 93 * S), "QuackTV", font=font, fill=(255, 255, 255), anchor="lm")
out = Path("app/src/main/res/drawable-xhdpi/tv_banner.png")
out.parent.mkdir(parents=True, exist_ok=True)
im.resize((320, 180), Image.LANCZOS).save(out)

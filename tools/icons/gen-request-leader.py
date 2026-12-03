"""Draw the row menu's "Request Leader" glyph: the menu's crown (the leader_*.png Transfer Leader shape, minus its base bar),
shrunk to the upper-left, with a small up-arrow at the bottom-right — "ask to move up to leader", laid out like the
invite icon's person + plus.

  -> Resources/rowmenu/request-leader_<size>.png   (white on transparent; the menu tints it the label colour)

House icon rule (Stellar-Design-Language.md): PRE-DRAWN per size, never one master scaled down. Sizes match
Plugin.RowMenuIcons.cs RowMenuIconSizes (16 / 24 / 32). Geometry is on a 24-unit grid (the Lucide-style grid the other
row-menu glyphs use), stroke 2.4 units with round caps/joins, but never thinner than 2 px so the 16 px drawing stays
crisp. 8x8 supersampled coverage keeps the diagonals anti-aliased.

Usage (conda python with Pillow):
    python tools/icons/gen-request-leader.py
"""
import os

from PIL import Image, ImageDraw

SIZES = [16, 24, 32]
SS = 8
OUT = os.path.join(os.path.dirname(__file__), "..", "..", "Resources", "rowmenu")

# Crown outline (closed) on the 24-unit grid, scaled 0.72 and shifted left. No base bar: at this scale it fuses with the
# crown at 16 px.
CROWN = [(2.5, 6.0), (7.5, 9.8), (12.0, 3.5), (16.5, 9.8), (21.5, 6.0), (18.7, 16.5), (5.3, 16.5)]
CROWN_SCALE, CROWN_DX, CROWN_DY = 0.72, -0.6, 4.0
# Up-arrow at the bottom-right: shaft + two head strokes.
ARROW_SHAFT = [(20.0, 21.5), (20.0, 10.5)]
ARROW_HEAD = [(17.4, 13.1), (20.0, 10.5), (22.6, 13.1)]


def crown_pt(p):
    return (p[0] * CROWN_SCALE + CROWN_DX, p[1] * CROWN_SCALE + CROWN_DY)


def draw(size):
    k = size * SS / 24.0
    stroke = max(2.0 * SS, 2.4 * k)
    big = Image.new("L", (size * SS, size * SS), 0)
    d = ImageDraw.Draw(big)

    def line(pts, closed=False):
        p = [(x * k, y * k) for x, y in pts]
        if closed:
            p = p + [p[0], p[1]]   # overrun one segment so the closing corner gets a proper join
        d.line(p, fill=255, width=int(round(stroke)), joint="curve")
        r = stroke / 2.0
        for x, y in p:   # round caps / joins
            d.ellipse((x - r, y - r, x + r, y + r), fill=255)

    line([crown_pt(p) for p in CROWN], closed=True)
    line(ARROW_SHAFT)
    line(ARROW_HEAD)

    alpha = big.resize((size, size), Image.LANCZOS)
    im = Image.new("RGBA", (size, size), (255, 255, 255, 0))
    im.putalpha(alpha)
    return im


def main():
    os.makedirs(OUT, exist_ok=True)
    for s in SIZES:
        path = os.path.join(OUT, f"request-leader_{s}.png")
        draw(s).save(path)
        print("wrote", os.path.normpath(path))


if __name__ == "__main__":
    main()

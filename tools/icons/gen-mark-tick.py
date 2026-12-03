"""Draw the row menu's "symbol in use" tick (approved prototype combatmeter-teammate-mark.html, MARK strip, 2026-12-03):
the small green check the game's own teammate-mark panel puts at a symbol's top-right when that symbol is on someone
(the game's img_confirm sprite lives inside a prefab with no loadable path, so it is redrawn here).

  -> Resources/rowmenu/mark-tick_<h>.png   (WIDTH x HEIGHT = 0.8h x h, green #5fd35f on transparent, drawn in colour —
                                            the menu draws it untinted)

House icon rule (Stellar-Design-Language.md): PRE-DRAWN per size, never one master scaled down. The slot is 8 x 10 canvas
units, so the sizes are 10 x 0.75 / 1 / 1.5 px per unit (1080p / 1440p / 4K) + 2x: heights 8, 10, 15, 20.
Plugin.TeammateMark.Ui.cs MarkTickHeights must match HEIGHTS.

Geometry (the prototype's CSS tick: a rotated L, 2.5 px stroke on a 10-unit box): a short leg from (0.10, 0.55) to
(0.40, 0.85) and a long leg up to (0.92, 0.08), round joins, stroke = max(2 px, 0.25 h) so it never goes faint.
8x8 supersampled coverage keeps the diagonals anti-aliased (SDL "icon edges must stay anti-aliased").

Usage (conda python with Pillow):
    python tools/icons/gen-mark-tick.py
"""
import math
import os

from PIL import Image, ImageDraw

HEIGHTS = [8, 10, 15, 20]
SS = 8
GREEN = (0x5F, 0xD3, 0x5F)
OUT = os.path.join(os.path.dirname(__file__), "..", "..", "Resources", "rowmenu")


def rnd(v):
    """Round half up (Python's round() is banker's)."""
    return math.floor(v + 0.5)


def draw_tick(h):
    w = max(1, rnd(h * 0.8))
    big = Image.new("L", (w * SS, h * SS), 0)
    d = ImageDraw.Draw(big)
    stroke = max(2.0, 0.25 * h) * SS
    pts = [(0.10 * w * SS, 0.55 * h * SS), (0.40 * w * SS, 0.85 * h * SS), (0.92 * w * SS, 0.08 * h * SS)]
    d.line(pts, fill=255, width=int(stroke), joint="curve")
    r = stroke / 2
    for x, y in (pts[0], pts[2]):   # round caps
        d.ellipse((x - r, y - r, x + r, y + r), fill=255)
    img = Image.new("RGBA", (w, h), GREEN + (0,))
    img.putalpha(big.resize((w, h), Image.BOX))
    return img


def main():
    os.makedirs(OUT, exist_ok=True)
    for h in HEIGHTS:
        path = os.path.join(OUT, f"mark-tick_{h}.png")
        draw_tick(h).save(path)
        print("wrote", os.path.normpath(path))


if __name__ == "__main__":
    main()

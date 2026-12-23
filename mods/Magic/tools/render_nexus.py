#!/usr/bin/env python3
"""Draws what "/magictest dump <landscape>" saved, seen from above at an angle, to judge the shape of a nexus without the game.
Usage: render_nexus.py out.png dump-a dump-b ... (paths without extension; needs Pillow and numpy)"""
import sys
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw

TEX = Path(__file__).resolve().parent.parent / "assets/magic/textures/block"
KNOWN = [("lava", (255, 120, 20)), ("water", (50, 90, 150)), ("obsidian", (38, 32, 48)), ("basalt", (74, 74, 80)), ("ice", (170, 205, 225)), ("snow", (225, 232, 240)),
         ("leaves", (62, 92, 48)), ("log", (92, 70, 48)), ("soil", (88, 104, 58)), ("grass", (96, 122, 62)), ("sand", (196, 178, 130)), ("gravel", (124, 118, 110)),
         ("peat", (62, 48, 38)), ("rock", (128, 124, 120)), ("", (110, 112, 100))]


def average(path):
    a = np.asarray(Image.open(path).convert("RGBA")).reshape(-1, 4).astype(float)
    return tuple((a[:, :3] * a[:, 3:]).sum(0) / a[:, 3].sum())


def look(code):
    """Colour, whether it glows, whether it fills its block."""
    dom, path = code.split(":") if ":" in code else ("game", code)
    if dom == "magic":
        p = path.split("-")
        full = p[0] not in ("leycluster", "glowplant")
        f = {"leycrystal": lambda: f"leycrystal/{p[1]}-{p[2]}1", "leycluster": lambda: f"leycrystal/bright-{p[2]}1", "glowplant": lambda: f"glowplant/{p[1]}-{p[2]}",
             "glowleaves": lambda: f"glowleaves/{p[1]}-{p[2]}", "leyground": lambda: f"leyground/{p[1]}1", "nexusheart": lambda: f"nexusheart/{p[1]}",
             "pearlwood": lambda: "pearlwood/side", "stormglass": lambda: "stormglass"}[p[0]]()
        return average(TEX / (f + ".png")), p[0] not in ("leyground", "pearlwood", "stormglass"), full
    small = any(k in path for k in ("tallgrass", "flower", "fern", "loose", "sapling", "mushroom", "layer", "stick", "berry", "bush", "vine", "lichen", "reed", "tule"))
    return next(c for k, c in KNOWN if k in path), "lava" in path, not small


def render(name, s=4):
    raw = open(name + ".bin", "rb").read()
    w, h = np.frombuffer(raw[:8], "<i4")
    v = np.frombuffer(raw[8:], "<u2").reshape(h, w, w)
    info = {int(l.split(" ", 1)[0]): look(l.split(" ", 1)[1]) for l in open(name + ".txt").read().splitlines() if not l.startswith("0 ")}
    solid = np.zeros(65536, bool)
    for i, (_, _, full) in info.items():
        solid[i] = full
    f = solid[v]
    pad = np.pad(f, 1)
    seen = (v > 0) & ~(pad[2:, 1:-1, 1:-1] & pad[1:-1, 2:, 1:-1] & pad[1:-1, 1:-1, 2:])
    ys, zs, xs = np.nonzero(seen)
    order = np.lexsort((ys, xs + zs))
    img = Image.new("RGB", (2 * w * s // 2 * 2, w * s + h * s + 2 * s), (16, 18, 30))
    d = ImageDraw.Draw(img)
    ox = w * s
    for i in order:
        x, y, z = int(xs[i]), int(ys[i]), int(zs[i])
        c, glow, full = info[int(v[y, z, x])]
        px, py = ox + (x - z) * s, (x + z) * s // 2 + (h - y) * s
        lit = 1.0 if glow else 0.62
        tone = lambda k: tuple(int(min(255, q * lit * k)) for q in c)
        if not full:
            d.rectangle((px - 1, py + s // 2, px + 1, py + s), fill=tone(1.1))
            continue
        half = s // 2
        d.polygon([(px, py), (px + s, py + half), (px, py + s), (px - s, py + half)], fill=tone(1.1))
        d.polygon([(px - s, py + half), (px, py + s), (px, py + 2 * s), (px - s, py + half + s)], fill=tone(0.86))
        d.polygon([(px + s, py + half), (px, py + s), (px, py + 2 * s), (px + s, py + half + s)], fill=tone(0.68))
    return img


out, names = sys.argv[1], sys.argv[2:]
cells = []
for n in names:
    im = render(n)
    im.thumbnail((640, 520))
    cell = Image.new("RGB", (640, 540), (16, 18, 30))
    cell.paste(im, ((640 - im.width) // 2, 20))
    ImageDraw.Draw(cell).text((10, 4), Path(n).name[5:], fill=(255, 255, 255))
    cells.append(cell)
cols = min(3, len(cells))
sheet = Image.new("RGB", (640 * cols, 540 * ((len(cells) + cols - 1) // cols)))
for i, c in enumerate(cells):
    sheet.paste(c, (640 * (i % cols), 540 * (i // cols)))
sheet.save(out)

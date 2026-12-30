#!/usr/bin/env python3
"""Draws the mod's textures and writes its block and item shapes. All art here is original.
Run from the mod folder: python3 tools/make_art.py (needs Pillow)."""
import json, random
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent / "assets" / "geologyprospecting"
S = 32


def save(img, name):
    p = ROOT / "textures" / (name + ".png")
    p.parent.mkdir(parents=True, exist_ok=True)
    img.save(p)


def shade(c, d):
    return tuple(max(0, min(255, int(v + d))) for v in c)


def mix(a, b, t):
    return tuple(x + (y - x) * t for x, y in zip(a, b))


def field(rng, cell):
    """Smooth noise that wraps around, 0 to 1."""
    n = S // cell
    g = [[rng.random() for _ in range(n)] for _ in range(n)]

    def at(x, y):
        fx, fy = x / cell, y / cell
        ix, iy = int(fx), int(fy)
        tx, ty = fx - ix, fy - iy
        tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)
        a = g[iy % n][ix % n] * (1 - tx) + g[iy % n][(ix + 1) % n] * tx
        b = g[(iy + 1) % n][ix % n] * (1 - tx) + g[(iy + 1) % n][(ix + 1) % n] * tx
        return a * (1 - ty) + b * ty
    return at


def ground(seed, stain, second):
    """Weathered rubble with a mineral stain soaking through it."""
    rng = random.Random(seed)
    img = Image.new("RGB", (S, S))
    big, small, patch = field(rng, 8), field(rng, 4), field(rng, 16)
    base = (112, 104, 94)
    for y in range(S):
        for x in range(S):
            t = big(x, y) * 0.6 + small(x, y) * 0.4
            soak = max(0, min(1, (patch(x, y) * 0.5 + big(x + 11, y + 5) * 0.5 - 0.25) * 2.6))
            c = mix(base, stain if small(x + 5, y) < 0.62 else second, 0.3 + soak * 0.6)
            img.putpixel((x, y), shade(c, (t - 0.5) * 60 + rng.randint(-7, 7)))
    # Broken stones: a lit upper edge and a dark lower one.
    for _ in range(16):
        x, y, w = rng.randrange(S), rng.randrange(S), rng.randint(2, 5)
        for i in range(w):
            for dy, d in ((0, 24), (2, -34)):
                px = ((x + i) % S, (y + dy + (i == 0 or i == w - 1) * (1 if dy == 0 else -1)) % S)
                img.putpixel(px, shade(img.getpixel(px), d))
    return img


GROUNDS = {
    "green": ((76, 140, 104), (62, 120, 132)), "pale": ((196, 188, 172), (168, 166, 164)), "yellow": ((190, 164, 70), (160, 146, 92)),
    "rust": ((158, 82, 42), (122, 54, 36)), "black": ((52, 48, 52), (74, 62, 62)),
}


def plant(seed, stem, petal, core, height, style):
    rng = random.Random(seed)
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

    def dot(x, y, c, d=0):
        if 0 <= x < S and 0 <= y < S:
            img.putpixel((x, y), shade(c, d) + (255,))

    for base in (7, 12, 16, 20, 25):
        top = S - height + rng.randint(-2, 4)
        lean = rng.uniform(-0.28, 0.28)
        x = base
        for i, y in enumerate(range(S - 1, top, -1)):
            x = int(round(base + lean * i))
            dot(x, y, stem, rng.randint(-12, 10))
            if i % 4 == 2 and y > top + 5:
                side = 1 if (i // 4 + base) % 2 else -1
                for k in range(1, 4):
                    dot(x + side * k, y - k // 2, stem, 14 - k * 9)
        if style == "head":      # thrift: a round head
            for dx in range(-3, 4):
                for dy in range(-2, 3):
                    if dx * dx + dy * dy * 1.6 <= 9:
                        dot(x + dx, top + dy, petal, rng.randint(-22, 18) - dy * 7)
        elif style == "star":    # catchfly: five petals
            for dx, dy in ((0, -2), (0, -1), (-2, 0), (-1, 0), (2, 0), (1, 0), (-1, 2), (1, 2), (-1, 1), (1, 1)):
                dot(x + dx, top + dy, petal, rng.randint(-14, 12) - dy * 6)
            dot(x, top, core)
        elif style == "face":    # violet: two petals up, three down
            for dx, dy, d in ((-1, -2, 16), (1, -2, 16), (-2, -1, 8), (2, -1, 8), (-1, -1, 8), (1, -1, 8), (-2, 1, -8), (2, 1, -8), (-1, 1, -4), (1, 1, -4), (0, 2, -14), (0, 1, 0), (-1, 0, 0), (1, 0, 0)):
                dot(x + dx, top + dy, petal, d)
            dot(x, top, core)
        else:                    # alyssum: a loose cloud of tiny flowers
            for _ in range(13):
                dot(x + rng.randint(-3, 3), top + rng.randint(-2, 4), petal, rng.randint(-26, 14))
    for x in range(4, 28):       # leaves at the foot
        for y in range(S - 1, S - 2 - rng.randint(0, 4), -1):
            if rng.random() < 0.75:
                dot(x, y, stem, rng.randint(-28, 6))
    return img


PLANTS = {
    "coppercatchfly": ((94, 128, 74), (204, 84, 142), (244, 214, 226), 26, "star"), "zincviolet": ((84, 126, 62), (226, 192, 62), (112, 74, 40), 20, "face"),
    "leadthrift": ((92, 128, 90), (218, 140, 172), (0, 0, 0), 24, "head"), "nickelalyssum": ((122, 140, 96), (226, 204, 70), (0, 0, 0), 22, "cloud"),
}


def plain(seed, c, noise, streaks=None):
    rng = random.Random(seed)
    img = Image.new("RGB", (S, S))
    f = field(rng, 8)
    lines = [rng.randint(-10, 10) for _ in range(S)]
    for y in range(S):
        for x in range(S):
            d = (f(x, y) - 0.5) * noise * 2 + rng.randint(-3, 3) + (lines[x] if streaks == "v" else 0)
            img.putpixel((x, y), shade(c, d))
    return img


def textures():
    for i, (k, (a, b)) in enumerate(GROUNDS.items()):
        for n in (1, 2):
            save(ground(100 + i * 10 + n, a, b), f"block/stainedrock/{k}{n}")
    for i, (k, v) in enumerate(PLANTS.items()):
        save(plant(40 + i, *v), f"block/indicatorplant/{k}")
    save(plain(1, (46, 50, 56), 9), "item/touchstone")
    save(plain(2, (190, 70, 48), 9), "block/stakecloth")
    save(plain(3, (186, 160, 112), 10), "item/sack")
    save(plain(4, (112, 82, 50), 9), "item/cord")

    streaked = plain(1, (46, 50, 56), 9)
    d = ImageDraw.Draw(streaked)
    for y, c in ((6, (158, 82, 42)), (13, (92, 160, 118)), (19, (214, 198, 150)), (26, (176, 172, 180))):
        d.line((5, y, 25, y - 3), fill=c)
        d.line((7, y + 1, 22, y - 1), fill=shade(c, -25))
    save(streaked, "item/touchstone-streaks")

    # A survey map: paper with contour lines, a vein and sample points.
    paper = plain(5, (214, 198, 160), 9)
    d = ImageDraw.Draw(paper)
    for r in (4, 8, 12):
        d.ellipse((10 - r, 12 - r, 10 + r + 3, 12 + r), outline=(150, 132, 100))
    d.line((3, 27, 13, 17, 28, 7), fill=(158, 62, 40))
    for p in ((6, 19), (19, 17), (24, 24), (15, 6)):
        d.rectangle((p[0], p[1], p[0] + 1, p[1] + 1), fill=(52, 60, 84))
    save(paper, "item/surveyreport")


FACES = ("north", "east", "south", "west", "up", "down")


def box(name, a, b, tex, only=None, rot=None, uv=None, full=()):
    """A box; every face shows as much of the texture as it is large, those in "full" all of it."""
    dx, dy, dz = (b[i] - a[i] for i in range(3))
    size = {"north": (dx, dy), "south": (dx, dy), "east": (dz, dy), "west": (dz, dy), "up": (dx, dz), "down": (dx, dz)}
    faces = {}
    for f in FACES:
        if only and f not in only:
            continue
        w, h = (min(16, v) for v in size[f])
        t = tex.get(f, tex["all"]) if isinstance(tex, dict) else tex
        faces[f] = {"texture": "#" + t, "uv": [0, 0, 16, 16] if f in full else uv or [0, 0, round(w, 2), round(h, 2)]}
    e = {"name": name, "from": list(a), "to": list(b), "faces": faces}
    if rot:
        e["rotationOrigin"] = rot[0]
        e.update(rot[1])
    return e


def shape(path, textures, elements, extra=None):
    p = ROOT / "shapes" / (path + ".json")
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(json.dumps({"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements, **(extra or {})}, indent=1) + "\n")


def shapes():
    mid = [8, 0, 8]
    ns = ("north", "south")
    shape("block/indicatorplant", {"plant": "geologyprospecting:block/indicatorplant/zincviolet"},
          [box(f"p{a}", (0, 0, 8), (16, 16, 8), "plant", ns, (mid, {"rotationY": a}), [0, 0, 16, 16]) for a in (45, -45)])

    shape("block/surveystake", {"wood": "game:block/wood/debarked/oak", "cloth": "geologyprospecting:block/stakecloth", "paper": "geologyprospecting:item/surveyreport"}, [
        box("post", (7.25, 0, 7.25), (8.75, 15, 8.75), "wood"),
        box("board", (4.5, 8, 6.75), (11.5, 13, 7.25), {"all": "wood", "north": "paper"}, full=("north",)),
        box("flag", (8.75, 13, 7.75), (13, 15, 8.25), "cloth")])

    shape("block/soundingrod", {"metal": "game:block/metal/ingot/iron", "cord": "geologyprospecting:item/cord"}, [
        box("rod", (7.4, 0, 7.4), (8.6, 14, 8.6), "metal"),
        box("head", (6.6, 14, 6.6), (9.4, 15.2, 9.4), "metal"),
        box("collar", (6.8, 0, 6.8), (9.2, 1.2, 9.2), "metal"),
        box("grip", (7.1, 9, 7.1), (8.9, 12, 8.9), "cord")])

    legs = [box(f"leg{x}{z}", (x, 0, z), (x + 2, 12, z + 2), "wood") for x in (1, 13) for z in (1, 13)]
    shape("block/assaytable", {
        "wood": "game:block/wood/debarked/oak", "top": "game:block/wood/table/normal/top", "metal": "game:block/metal/plate/copper",
        "clay": "game:block/clay/hardened/brown", "rock": "game:block/stone/rock/granite1", "paper": "geologyprospecting:item/surveyreport"}, legs + [
        box("board", (0, 12, 0), (16, 14, 16), {"all": "wood", "up": "top"}),
        box("shelf", (1.5, 4, 1.5), (14.5, 5, 14.5), "wood"),
        box("scalefoot", (3, 14, 10), (6, 14.5, 13), "metal"),
        box("scalepost", (4.25, 14.5, 11.25), (4.75, 20, 11.75), "metal"),
        box("scalebeam", (1, 19.5, 11.25), (8, 20, 11.75), "metal"),
        box("panleft", (0.6, 16.5, 10.5), (2.6, 16.9, 12.5), "metal"),
        box("panright", (6.4, 16.5, 10.5), (8.4, 16.9, 12.5), "metal"),
        box("cordleft", (1.5, 16.9, 11.4), (1.7, 19.5, 11.6), "metal"),
        box("cordright", (7.3, 16.9, 11.4), (7.5, 19.5, 11.6), "metal"),
        box("dish", (10.5, 14, 9.5), (14, 15.2, 13), "clay"),
        box("rubble", (11.2, 15.2, 10.2), (13.3, 16, 12.3), "rock"),
        box("paper", (3, 14, 2), (11, 14.1, 7.5), "paper", full=("up",)),
        box("sampleA", (3, 5, 4), (6, 7.5, 7), "rock"), box("sampleB", (9, 5, 7), (12.5, 7, 11), "rock")])

    shape("item/touchstone", {"stone": "geologyprospecting:item/touchstone", "streaks": "geologyprospecting:item/touchstone-streaks"},
          [box("slab", (4.5, 0, 6), (11.5, 1.5, 10), {"all": "stone", "up": "streaks"}, full=("up",))])

    shape("item/coredrill", {"metal": "game:block/metal/ingot/iron", "wood": "game:block/wood/debarked/oak", "cord": "geologyprospecting:item/cord"}, [
        box("bit", (7, 0, 7), (9, 1.6, 9), "metal"),
        box("teeth", (6.7, 1.6, 6.7), (9.3, 2.6, 9.3), "metal"),
        box("tube", (7.2, 2.6, 7.2), (8.8, 12, 8.8), "metal"),
        box("wrap", (7, 11, 7), (9, 13, 9), "cord"),
        box("bar", (3, 13, 7.25), (13, 14.5, 8.75), "wood")])

    shape("item/rocksample", {"sack": "geologyprospecting:item/sack", "cord": "geologyprospecting:item/cord"}, [
        box("bag", (5.5, 0, 5.5), (10.5, 4, 10.5), "sack"), box("neck", (6.6, 4, 6.6), (9.4, 5, 9.4), "cord"), box("frill", (6, 5, 6), (10, 6.2, 10), "sack")])

    shape("item/surveyreport", {"paper": "geologyprospecting:item/surveyreport"}, [box("sheet", (3, 0, 3), (13, 0.2, 13), "paper", full=("up", "down"))])


ICON = '''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100" width="100" height="100">
<path fill="#fff" d="M38 30 L30 14 Q50 22 70 14 L62 30 Z"/>
<path fill="#fff" d="M36 35 H64 V41 H36 Z"/>
<path fill="#fff" fill-rule="evenodd" d="M37 46 H63 C82 56 88 88 74 88 H26 C12 88 18 56 37 46 Z M40 74 L50 58 L62 66 L60 78 L46 80 Z"/>
</svg>
'''

if __name__ == "__main__":
    textures()
    shapes()
    (ROOT / "textures/icons").mkdir(parents=True, exist_ok=True)
    (ROOT / "textures/icons/sample.svg").write_text(ICON)

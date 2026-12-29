#!/usr/bin/env python3
"""Draws the mod's textures. All art here is original.
Run from the mod folder: python3 tools/make_art.py (needs Pillow)."""
import colorsys, math, random
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent / "assets" / "magic" / "textures"
S = 32
# dark, middle, light
ASPECTS = {
    "fire": ((122, 22, 10), (226, 78, 24), (255, 206, 110)),
    "water": ((12, 40, 110), (38, 112, 214), (150, 214, 255)),
    "earth": ((70, 42, 20), (160, 106, 52), (236, 196, 130)),
    "air": ((112, 142, 158), (182, 212, 222), (246, 252, 255)),
    "frost": ((36, 104, 142), (104, 200, 232), (226, 250, 255)),
    "life": ((16, 84, 40), (62, 182, 84), (190, 250, 150)),
    "light": ((164, 122, 40), (246, 212, 104), (255, 250, 214)),
    "shadow": ((26, 12, 46), (92, 48, 146), (196, 140, 240)),
}
PALETTES = {
    "ice": ((58, 96, 130), (134, 206, 236), (236, 250, 255)),
    "teal": ((18, 82, 78), (48, 178, 150), (190, 250, 214)),
    "violet": ((72, 28, 104), (190, 76, 200), (250, 190, 244)),
    "amber": ((120, 66, 18), (228, 156, 44), (255, 234, 160)),
    "aqua": ((24, 84, 110), (70, 184, 200), (214, 248, 246)),
}


def save(img, name):
    p = ROOT / (name + ".png")
    p.parent.mkdir(parents=True, exist_ok=True)
    img.save(p)


def mix(a, b, t):
    t = max(0, min(1, t))
    return tuple(x + (y - x) * t for x, y in zip(a, b))


def ramp(c, t):
    return mix(c[0], c[1], t * 2) if t < 0.5 else mix(c[1], c[2], t * 2 - 1)


def rgb(c, a=255):
    return tuple(max(0, min(255, int(v))) for v in c) + (a,)


def pearl(c, phase, amount):
    """Mother-of-pearl: the hue drifts a little across the surface."""
    h, s, v = colorsys.rgb_to_hsv(*(x / 255 for x in c))
    other = colorsys.hsv_to_rgb((h + 0.14 * math.sin(phase)) % 1, min(1, s * 0.9 + 0.06), min(1, v * 1.04))
    return mix(c, tuple(x * 255 for x in other), amount)


def noise(rng, cell):
    """Smooth noise that wraps around, 0 to 1."""
    n = S // cell
    g = [[rng.random() for _ in range(n)] for _ in range(n)]

    def at(x, y):
        ix, iy = int(x / cell), int(y / cell)
        tx, ty = x / cell - ix, y / cell - iy
        tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)
        a = g[iy % n][ix % n] * (1 - tx) + g[iy % n][(ix + 1) % n] * tx
        b = g[(iy + 1) % n][ix % n] * (1 - tx) + g[(iy + 1) % n][(ix + 1) % n] * tx
        return a * (1 - ty) + b * ty
    return at


def crystal(seed, c, lift):
    """Facets: each pixel belongs to the nearest of a few points, each facet with its own slant of light."""
    rng = random.Random(seed)
    pts = [(rng.uniform(0, S), rng.uniform(0, S), rng.uniform(0.15, 0.75), rng.uniform(0, math.tau)) for _ in range(11)]
    img = Image.new("RGBA", (S, S))
    for y in range(S):
        for x in range(S):
            near = []
            for px, py, tone, slant in pts:
                dx, dy = (x - px + S / 2) % S - S / 2, (y - py + S / 2) % S - S / 2
                near.append((dx * dx + dy * dy, tone + (dx * math.cos(slant) + dy * math.sin(slant)) * 0.028))
            near.sort()
            edge = math.sqrt(near[1][0]) - math.sqrt(near[0][0])
            t = near[0][1] + lift + (0.3 if edge < 0.9 else 0)
            img.putpixel((x, y), rgb(pearl(ramp(c, max(0, min(1, t))), (x + 2 * y) * math.tau / S, 0.35)))
    return img


def soil(seed, c):
    rng = random.Random(seed)
    big, small = noise(rng, 8), noise(rng, 4)
    img = Image.new("RGBA", (S, S))
    for y in range(S):
        for x in range(S):
            t = big(x, y) * 0.55 + small(x, y) * 0.45
            base = mix((92, 88, 96), mix(c[0], c[1], 0.3), 0.6)
            col = mix(base, c[1], (t - 0.32) * 2)
            if rng.random() < 0.045:
                col = c[2]
            img.putpixel((x, y), rgb(pearl(mix(col, (0, 0, 0), rng.random() * 0.14), x * math.tau / S + big(x, y) * 5, 0.5)))
    return img


def leaves(seed, c, lift):
    rng = random.Random(seed)
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    for i in range(95):
        x, y, tone = rng.randrange(S), rng.randrange(S), rng.uniform(0.1, 0.8) + lift + i / 500
        for dx, dy, d in ((0, 0, 0.1), (1, 0, 0), (0, 1, -0.05), (1, 1, -0.12), (2, 1, -0.15), (-1, 0, 0.05)):
            img.putpixel(((x + dx) % S, (y + dy) % S), rgb(pearl(ramp(c, max(0, min(1, tone + d))), (x + y) * 0.3, 0.4)))
    return img


def wood(top):
    rng = random.Random(5 + top)
    grain = noise(rng, 4)
    img = Image.new("RGBA", (S, S))
    c = ((104, 98, 112), (182, 176, 190), (242, 236, 244))
    for y in range(S):
        for x in range(S):
            if top:
                r = math.hypot(x - 15.5, y - 15.5)
                t = 0.55 + 0.25 * math.sin(r * 1.5 + grain(x, y) * 1.5) if r < 14.5 else 0.2
            else:
                t = 0.3 + 0.5 * grain(x, y // 4) + 0.12 * math.sin(x * math.tau / 8)
            img.putpixel((x, y), rgb(pearl(ramp(c, max(0, min(1, t))), (x * 2 + y) * math.tau / S, 0.8)))
    return img


def plant(kind, c, seed):
    rng = random.Random(seed)
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    stem = mix(c[0], (20, 40, 34), 0.35)

    def dot(x, y, col):
        x, y = int(round(x)), int(round(y))
        if 0 <= x < S and 0 <= y < S:
            img.putpixel((x, y), rgb(col))

    if kind == "frond":
        for i in range(7):
            lean, high = (i - 3) * 3.6 + rng.uniform(-1, 1), rng.uniform(15, 27) - abs(i - 3) * 2
            for s in range(40):
                t = s / 39
                x, y = 16 + lean * t ** 1.5, 31 - high * (t - 0.12 * t * t * abs(i - 3))
                dot(x, y, ramp(c, 0.1 + 0.85 * t))
                dot(x + 1, y, ramp(c, 0.05 + 0.7 * t))
                if s % 6 == 3 and t > 0.3:
                    dot(x - 1, y - 1, ramp(c, 1)); dot(x + 2, y - 1, ramp(c, 0.9))
    elif kind == "cap":
        for cx, h, w in ((10, 11, 5), (19, 20, 7), (26, 8, 4)):
            for y in range(31 - h, 32):
                dot(cx, y, mix(c[2], stem, 0.45)); dot(cx + 1, y, mix(c[2], stem, 0.7))
            for dy in range(w):
                half = w * math.sqrt(1 - (1 - (dy + 1) / w) ** 2)
                for x in range(int(cx - half), int(cx + half) + 2):
                    t = 0.45 + 0.4 * dy / w + (0.35 if (x * 7 + dy * 5) % 11 == 0 else 0)
                    dot(x, 31 - h - w + dy + 1, pearl(ramp(c, min(1, t)), x * 0.7, 0.5))
    else:
        for sx, lean, h in ((12, -5, 22), (18, 6, 25), (15, 1, 16)):
            for s in range(30):
                t = s / 29
                dot(sx + lean * t * t, 31 - h * t, mix(stem, c[1], t * 0.4))
            bx, by = sx + lean, 31 - h
            for dy in range(7):
                half = 1 + dy * 0.45
                for x in range(int(bx - half), int(bx + half) + 1):
                    dot(x, by + dy, pearl(ramp(c, 0.45 + dy * 0.08), dy + x, 0.4))
            dot(bx, by + 7, c[2]); dot(bx, by + 8, c[2])
    return img


def heart(level):
    """Rings of every colour, whiter for stronger nexuses."""
    img = Image.new("RGBA", (S, S))
    for y in range(S):
        for x in range(S):
            r, a = math.hypot(x - 15.5, y - 15.5) / 16, math.atan2(y - 15.5, x - 15.5)
            hue = (a / math.tau + r * 0.8) % 1
            c = tuple(v * 255 for v in colorsys.hsv_to_rgb(hue, 0.42 - 0.07 * level, 1))
            shine = 0.55 + 0.45 * math.cos(r * 9 - a * (level + 2))
            img.putpixel((x, y), rgb(mix(mix((120, 124, 150), c, 0.75), (255, 255, 255), shine * 0.5 + (0.4 if r < 0.25 else 0))))
    return img


for i, (code, c) in enumerate(ASPECTS.items()):
    for v in (1, 2):
        save(crystal(i * 10 + v, c, 0), f"block/leycrystal/dim-{code}{v}")
        save(crystal(i * 10 + v, c, 0.28), f"block/leycrystal/bright-{code}{v}")
def brew(seed, c):
    """A liquid with slow swirls in it."""
    rng = random.Random(seed)
    a, b = noise(rng, 8), noise(rng, 16)
    img = Image.new("RGBA", (S, S))
    for y in range(S):
        for x in range(S):
            swirl = 0.5 + 0.5 * math.sin(6 * b(x, y) + 4 * a(x, y))
            img.putpixel((x, y), rgb(ramp(c, 0.25 + 0.5 * swirl)))
    return img


for i, (code, c) in enumerate({"water": ((22, 52, 78), (52, 98, 128), (130, 176, 196)), **{"potion-" + a: c for a, c in ASPECTS.items()}}.items()):
    save(brew(700 + i, c), f"block/brew/{code}")
for i, (code, c) in enumerate(PALETTES.items()):
    save(soil(100 + i, c), f"block/leyground/{code}1")
    save(soil(200 + i, c), f"block/leyground/{code}2")
    save(leaves(300 + i, c, 0), f"block/glowleaves/dim-{code}")
    save(leaves(300 + i, c, 0.3), f"block/glowleaves/bright-{code}")
    for k, kind in enumerate(("frond", "cap", "bell")):
        save(plant(kind, c, 400 + i * 10 + k), f"block/glowplant/{kind}-{code}")
for i, tier in enumerate(("minor", "major", "great", "overloaded")):
    save(heart(i), f"block/nexusheart/{tier}")
save(heart(5), "block/nexusheart/restored")
save(crystal(910, ((52, 52, 58), (104, 104, 112), (168, 168, 176)), 0), "block/spentcrystal")
save(wood(0), "block/pearlwood/side")
save(wood(1), "block/pearlwood/top")
save(crystal(900, ((40, 62, 74), (120, 162, 176), (230, 246, 250)), 0.05), "block/stormglass")

"""Makes the slow and calm river surface textures from the game's own water textures (0.8.1).
Usage: python3 gen_surfaces.py <folder with water.png and water2.png> <output folder>
Slow: the same grain with most of its contrast taken out, a touch darker: a smooth, glassy surface.
Calm: the grain under soft ripple bands, so the moving surface reads as rippling. Both tile.
The game tints them with the climate water colour, as it does vanilla water."""
import math, sys
from PIL import Image

src, out = sys.argv[1], sys.argv[2]

def load(name):
    return Image.open(f"{src}/{name}").convert("RGBA")

def slow(im):
    px = im.load(); w, h = im.size
    vals = [px[x, y][0] for y in range(h) for x in range(w)]
    mean = sum(vals) / len(vals)
    o = Image.new("RGBA", im.size); po = o.load()
    for y in range(h):
        for x in range(w):
            v = px[x, y][0]
            # Long gentle streaks along one axis keep a hint of movement without ripples.
            streak = 6 * math.sin(2 * math.pi * (y / h * 2 + 0.15 * math.sin(2 * math.pi * x / w)))
            nv = int(max(0, min(255, mean - 12 + (v - mean) * 0.3 + streak)))
            po[x, y] = (nv, nv, nv, 160)
    return o

def calm(im, phase):
    px = im.load(); w, h = im.size
    vals = [px[x, y][0] for y in range(h) for x in range(w)]
    lo, hi = min(vals), max(vals)
    o = Image.new("RGBA", im.size); po = o.load()
    for y in range(h):
        for x in range(w):
            v = px[x, y][0]
            g = (v - lo) / max(1, hi - lo)
            # Short broken ripple crests: three per tile, bent by two waves sideways, and faded in and out along
            # their length so they read as wavelets rather than stripes. Whole periods only, so the tile repeats.
            u = x / w + phase
            t = 2 * math.pi * (3 * y / h + 0.3 * math.sin(2 * math.pi * u) + 0.12 * math.sin(6 * math.pi * u + 1.3) + phase)
            fade = 0.5 + 0.5 * math.sin(2 * math.pi * (2 * u + y / h))
            crest = (max(0.0, math.sin(t)) ** 4) * (0.35 + 0.65 * fade) * (0.6 + 0.8 * g)
            nv = int(max(0, min(255, 0.85 * v + 12 + 45 * crest)))
            po[x, y] = (nv, nv, nv, 178)
    return o

slow(load("water.png")).save(f"{out}/riverslow.png")
slow(load("water2.png")).save(f"{out}/riverslow2.png")
calm(load("water.png"), 0.0).save(f"{out}/rivercalm.png")
calm(load("water2.png"), 0.5).save(f"{out}/rivercalm2.png")

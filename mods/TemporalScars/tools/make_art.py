#!/usr/bin/env python3
"""Draws the mod's textures and writes its block and item shapes. All art here is original.
Run from the mod folder: python3 tools/make_art.py (needs Pillow)."""
import json, math, random
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent / "assets" / "temporalscars"
S = 32


def shade(c, d):
    return tuple(max(0, min(255, int(v + d))) for v in c[:3])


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


def save(img, name):
    p = ROOT / "textures" / (name + ".png")
    p.parent.mkdir(parents=True, exist_ok=True)
    img.save(p)


def paint(name, seed, fn, mode="RGB"):
    rng = random.Random(seed)
    big, small = field(rng, 8), field(rng, 4)
    img = Image.new(mode, (S, S))
    for y in range(S):
        for x in range(S):
            img.putpixel((x, y), fn(x, y, big(x, y), small(x, y), rng))
    save(img, name)
    return img


def soil(x, y, b, s, r):
    # Dead, greyish earth with rust soaked into it in blotches.
    rust = max(0, min(1, (b * 0.7 + s * 0.3 - 0.42) * 4))
    c = mix((104, 92, 82), (138, 80, 48), rust * 0.75)
    return shade(c, (s - 0.5) * 34 + r.randint(-9, 9))


def metal(base, rust, seam):
    def fn(x, y, b, s, r):
        c = mix(base, rust, max(0, min(1, (b * 0.6 + s * 0.4 - 0.4) * 3)))
        d = (s - 0.5) * 18 + r.randint(-5, 5)
        if seam and (x % 16 == 0 or y % 16 == 0):
            d -= 34
        elif seam and (x % 16 == 1 or y % 16 == 1):
            d += 16
        elif seam and x % 16 in (3, 13) and y % 16 in (3, 13):
            d += 38
        return shade(c, d)
    return fn


def crystal(dark, light, alpha):
    def fn(x, y, b, s, r):
        # Facets: straight bands that change direction, with bright edges.
        k = (x * 2 + y + int(b * 10)) % 17
        t = k / 17
        c = shade(mix(dark, light, 0.25 + t * 0.6), r.randint(-4, 4) + (40 if k == 16 else 0))
        return c + (alpha,)
    return fn


def grass(x, y, blades):
    return blades.get((x, y), (0, 0, 0, 0))


def textures():
    for i in range(1, 4):
        paint(f"block/rustedsoil{i}", 10 + i, soil)
    paint("block/wreckplating", 20, metal((86, 80, 76), (134, 72, 42), True))
    paint("block/wreckage", 21, metal((96, 88, 82), (150, 82, 44), False))
    paint("block/cagemetal", 22, metal((112, 104, 92), (130, 112, 84), True))
    paint("block/brass", 23, metal((176, 138, 74), (150, 108, 58), False))
    paint("block/shard", 30, crystal((28, 104, 98), (112, 232, 200), 255), "RGBA")
    paint("block/frozen", 31, crystal((130, 158, 178), (226, 242, 250), 215), "RGBA")
    paint("block/cageglass", 32, crystal((58, 128, 124), (150, 226, 206), 130), "RGBA")

    def heart(x, y, b, s, r):
        d = math.hypot(x - 15.5, y - 15.5) / 16
        swirl = (math.atan2(y - 15.5, x - 15.5) * 2 + d * 7) % (2 * math.pi) / (2 * math.pi)
        return shade(mix((236, 255, 246), (34, 148, 134), min(1, d * 0.8 + abs(swirl - 0.5) * 0.7)), r.randint(-6, 6)) + (255,)
    paint("block/heart", 33, heart, "RGBA")
    paint("item/lozenge", 34, lambda x, y, b, s, r: shade(mix((214, 164, 72), (96, 204, 178), max(0, b * 1.6 - 0.7)), r.randint(-6, 6)))
    paint("item/cord", 35, lambda x, y, b, s, r: shade((116, 88, 60), (12 if (x + y) % 6 < 3 else -14) + r.randint(-6, 6)))

    for n in (1, 2, 3):
        rng, blades = random.Random(40 + n), {}
        for _ in range(17):
            x, lean, h = rng.uniform(2, 29), rng.uniform(-0.35, 0.35), rng.randint(6, 20)
            c = mix((128, 100, 70), (152, 78, 42), rng.random())
            for k in range(h):
                px = int(round(x + lean * k + 0.012 * lean * k * k))
                if 0 <= px < S:
                    blades[(px, S - 1 - k)] = shade(c, k * 2 - 22 + rng.randint(-8, 8)) + (255,)
        paint(f"block/rusttuft{n}", 50, lambda x, y, b, s, r, bl=blades: grass(x, y, bl), "RGBA")


FACES = ("north", "east", "south", "west", "up", "down")


def box(name, a, b, tex, rot=None, glow=0, only=None):
    dx, dy, dz = (abs(b[i] - a[i]) for i in range(3))
    size = {"north": (dx, dy), "south": (dx, dy), "east": (dz, dy), "west": (dz, dy), "up": (dx, dz), "down": (dx, dz)}
    faces = {}
    for f in FACES:
        if only and f not in only:
            continue
        w, h = (min(16, v) for v in size[f])
        faces[f] = {"texture": "#" + tex, "uv": [0, 0, round(w, 2), round(h, 2)]}
        if glow:
            faces[f]["glow"] = glow
    e = {"name": name, "from": [round(v, 2) for v in a], "to": [round(v, 2) for v in b], "faces": faces}
    if rot:
        e["rotationOrigin"], turn = rot
        e.update(turn)
    return e


def shape(path, textures, elements):
    p = ROOT / "shapes" / (path + ".json")
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(json.dumps({"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}, indent=1) + "\n")


T = "temporalscars:block/"


def spikes(seed, count, height, spread, tex, glow):
    rng, out = random.Random(seed), []
    for i in range(count):
        a, r = i * 2 * math.pi / count + rng.uniform(-0.3, 0.3), 0 if i == 0 else rng.uniform(0.4, 1) * spread
        x, z, w = 8 + math.cos(a) * r, 8 + math.sin(a) * r, rng.uniform(0.7, 1.3) * (1.25 if i == 0 else 1)
        h = height * (1 if i == 0 else rng.uniform(0.4, 0.8))
        turn = {"rotationX": round(math.sin(a) * r * 5, 1), "rotationY": rng.choice((0, 22.5, 45)), "rotationZ": round(-math.cos(a) * r * 5, 1)}
        pivot = [round(x, 2), 0, round(z, 2)]
        out.append(box(f"spike{i}", (x - w, -0.5, z - w), (x + w, h * 0.75, z + w), tex, (pivot, turn), glow))
        out.append(box(f"tip{i}", (x - w * 0.55, h * 0.75, z - w * 0.55), (x + w * 0.55, h, z + w * 0.55), tex, (pivot, turn), glow))
    return out


def shapes():
    mid = [8, 0, 8]
    cross = [box(f"p{a}", (0, 0, 8), (16, 16, 8), "tuft", (mid, {"rotationY": a}), only=("north", "south")) for a in (45, -45)]
    shape("block/rusttuft", {"tuft": T + "rusttuft1"}, cross)
    for i, (size, n, h, r) in enumerate((("small", 3, 5, 2.5), ("medium", 5, 8, 3.5), ("large", 8, 13, 4.5))):
        shape(f"block/shardcluster-{size}", {"shard": T + "shard"}, spikes(60 + i, n, h, r, "shard", 90))
    shape("block/frozencrystals", {"frozen": T + "frozen"}, spikes(70, 6, 11, 4, "frozen", 40))

    rng = random.Random(80)
    drops = []
    for i in range(9):
        x, y, z, l = rng.uniform(1, 14), rng.uniform(0, 12), rng.uniform(1, 14), rng.uniform(1.2, 3)
        drops.append(box(f"drop{i}", (x, y, z), (x + 0.5, y + l, z + 0.5), "frozen", glow=30))
    shape("block/stilldrops", {"frozen": T + "frozen"}, drops)

    metal = {"rust": T + "wreckage", "plate": T + "wreckplating", "brass": T + "brass"}
    shape("block/wreckage", metal, [
        box("base", (1, 0, 2), (14, 4, 13), "plate", ((8, 0, 8), {"rotationZ": 6})),
        box("casing", (4, 3, 4), (12, 9, 11), "plate", ((8, 3, 8), {"rotationX": -14, "rotationY": 20})),
        box("beam", (6, 2, -1), (8, 4, 17), "rust", ((7, 3, 8), {"rotationX": 22})),
        box("rod", (11, 0, 11), (12, 14, 12), "rust", ((11, 0, 11), {"rotationZ": -18})),
        box("dial", (5, 9, 5), (10, 10, 10), "brass", ((8, 9, 8), {"rotationX": -14, "rotationY": 20})),
    ])
    shape("block/relic", metal, [
        box("body", (4, -1, 5), (11, 4, 10), "rust", ((8, 0, 8), {"rotationZ": 14, "rotationY": 25})),
        box("rim", (3, 1, 6), (12, 2.5, 9), "brass", ((8, 0, 8), {"rotationZ": 14, "rotationY": 25})),
        box("haft", (7, 0, 2), (8, 9, 3), "rust", ((7, 0, 2), {"rotationX": 28})),
        box("plate", (10, 0, 10), (14, 1, 14), "plate", ((12, 0, 12), {"rotationY": 30})),
    ])
    c = [8, 8, 8]
    shape("block/heart", {"heart": T + "heart", "shard": T + "shard"}, [
        box("core", (4.5, 4.5, 4.5), (11.5, 11.5, 11.5), "heart", (c, {"rotationX": 45, "rotationY": 35}), 255),
        box("core2", (5, 5, 5), (11, 11, 11), "heart", (c, {"rotationY": 45, "rotationZ": 45}), 255),
        box("ring1", (0, 7.5, 7.5), (16, 8.5, 8.5), "shard", (c, {"rotationY": 20, "rotationZ": 25}), 200),
        box("ring2", (7.5, 7.5, 0), (8.5, 8.5, 16), "shard", (c, {"rotationX": 30}), 200),
        box("ring3", (7.5, 0, 7.5), (8.5, 16, 8.5), "shard", (c, {"rotationX": 15, "rotationZ": -20}), 200),
    ])

    cage = {"metal": T + "cagemetal", "glass": T + "cageglass", "brass": T + "brass", "shard": T + "shard"}
    shape("block/cage-rib", cage, [box("rib", (0, 0, 0), (16, 16, 16), "metal")])
    edges = []
    for a in (0, 14):
        for b in (0, 14):
            edges += [box(f"x{a}{b}", (0, a, b), (16, a + 2, b + 2), "metal"), box(f"y{a}{b}", (a, 2, b), (a + 2, 14, b + 2), "metal"), box(f"z{a}{b}", (a, b, 2), (a + 2, b + 2, 14), "metal")]
    shape("block/cage-panel", cage, edges + [box("glass", (1, 1, 1), (15, 15, 15), "glass", glow=30)])
    regulator = [box("body", (1, 1, 1), (15, 15, 15), "metal")]
    for ax in range(3):
        for name, lo, hi, side, tex, glow in (("rod", 0, 16, 4, "brass", 0), ("eye", -0.2, 16.2, 6, "shard", 160)):
            a, b = [side] * 3, [16 - side] * 3
            a[ax], b[ax] = lo, hi
            regulator.append(box(f"{name}{ax}", a, b, tex, glow=glow))
    shape("block/cage-regulator", cage, regulator)

    shape("block/anchor", {"metal": T + "cagemetal", "brass": T + "brass", "frozen": T + "frozen", "shard": T + "shard"}, [
        box("foot", (2, 0, 2), (14, 2, 14), "metal"), box("step", (4, 2, 4), (12, 4, 12), "brass"), box("post", (7, 4, 7), (9, 8, 9), "metal"),
        *[box(f"arm{a}", (7.5, 4, 2.5), (8.5, 13, 3.5), "brass", ((8, 4, 8), {"rotationY": a})) for a in (0, 90, 180, 270)],
        box("ringx", (2.5, 12, 7.5), (13.5, 13, 8.5), "brass"), box("ringz", (7.5, 12, 2.5), (8.5, 13, 13.5), "brass"),
        box("stone", (6.2, 7.8, 6.2), (9.8, 11.4, 9.8), "frozen", ((8, 9.6, 8), {"rotationX": 45, "rotationZ": 35}), 140),
    ])
    shape("block/condenser", {"metal": T + "cagemetal", "brass": T + "brass", "glass": T + "cageglass", "shard": T + "shard"}, [
        box("base", (1, 0, 1), (15, 4, 15), "metal"), box("top", (2, 14, 2), (14, 16, 14), "metal"), box("bowl", (4, 4, 4), (12, 5, 12), "brass"),
        *[box(f"post{x}{z}", (x, 4, z), (x + 1.5, 14, z + 1.5), "brass") for x in (2, 12.5) for z in (2, 12.5)],
        box("drip", (7.2, 9, 7.2), (8.8, 14, 8.8), "shard", glow=160), box("glass", (3.6, 5, 3.6), (12.4, 14, 12.4), "glass", glow=30),
    ])
    engine = {"metal": T + "cagemetal", "brass": T + "brass", "shard": T + "shard", "wood": "game:block/wood/debarked/oak"}
    shape("block/engine", engine, [
        box("base", (0, 0, 0), (16, 3, 14), "metal"), box("back", (1, 3, 0), (15, 15, 4), "metal"), box("left", (1, 3, 4), (4, 13, 13), "metal"), box("right", (12, 3, 4), (15, 13, 13), "metal"),
        box("cap", (1, 13, 4), (15, 15, 13), "brass"), box("eye", (5, 5, -0.4), (11, 11, 0), "shard", glow=200),
    ])
    shape("block/engine-axle", engine, [
        box("axle", (6.5, 6.5, 4), (9.5, 9.5, 16), "wood"), box("wheel", (5, 5, 5), (11, 11, 7), "brass"), box("wheel2", (5, 5, 5.2), (11, 11, 6.8), "brass", (c, {"rotationZ": 45})), box("glow", (6, 6, 9), (10, 10, 10), "shard", glow=200),
    ])

    shape("item/temporalshard", {"shard": T + "shard"}, [
        box("a", (6.5, 0, 6.5), (9.5, 8, 9.5), "shard", ((8, 0, 8), {"rotationZ": 12, "rotationY": 20}), 90), box("tip", (7.2, 8, 7.2), (8.8, 11, 8.8), "shard", ((8, 0, 8), {"rotationZ": 12, "rotationY": 20}), 90),
        box("b", (8, 0, 7), (10, 5, 9), "shard", ((9, 0, 8), {"rotationZ": -24}), 90)])
    shape("item/frozencrystal", {"frozen": T + "frozen"}, [
        box("a", (6.5, 0, 6.5), (9.5, 9, 9.5), "frozen", ((8, 0, 8), {"rotationY": 45}), 40), box("tip", (7.2, 9, 7.2), (8.8, 11.5, 8.8), "frozen", ((8, 0, 8), {"rotationY": 45}), 40)])
    shape("item/rustedrelic", metal, [
        box("ring", (4, 0, 4), (12, 2, 12), "rust"), box("ring2", (4, 0.2, 4), (12, 1.8, 12), "rust", ((8, 0, 8), {"rotationY": 45})), box("hub", (6, 0, 6), (10, 3.5, 10), "brass"), box("pin", (7.4, 3, 7.4), (8.6, 6, 8.6), "rust", ((8, 3, 8), {"rotationX": 12}))])
    shape("item/charm", {"cord": "temporalscars:item/cord", "shard": T + "shard", "brass": T + "brass"}, [
        box("frame", (5, 0, 7), (11, 6, 9), "brass", ((8, 3, 8), {"rotationZ": 45})), box("stone", (6.2, 1.2, 6.4), (9.8, 4.8, 9.6), "shard", ((8, 3, 8), {"rotationZ": 45}), 120),
        box("cordl", (5, 7, 7.7), (5.6, 14, 8.3), "cord", ((8, 7, 8), {"rotationZ": -8})), box("cordr", (10.4, 7, 7.7), (11, 14, 8.3), "cord", ((8, 7, 8), {"rotationZ": 8})), box("cordt", (4.2, 13.6, 7.7), (11.8, 14.2, 8.3), "cord")])
    shape("item/lozenge", {"lozenge": "temporalscars:item/lozenge"}, [
        box("a", (5.5, 0, 6), (10.5, 1.8, 10), "lozenge"), box("b", (6, 0, 5.5), (10, 1.8, 10.5), "lozenge"), box("c", (6.3, 1.8, 6.3), (9.7, 2.3, 9.7), "lozenge")])


textures()
shapes()

#!/usr/bin/env python3
"""Writes the sluice box shape and the pebble overlay for bar gravel. Run from the mod folder."""
import json, random, struct, zlib

SIDES = ["north", "east", "south", "west", "up", "down"]


def box(name, a, b, tex, **extra):
    size = {"north": (0, 1), "south": (0, 1), "east": (2, 1), "west": (2, 1), "up": (0, 2), "down": (0, 2)}
    faces = {}
    for side in SIDES:
        w, h = (min(16, abs(b[i] - a[i])) for i in size[side])
        faces[side] = {"texture": "#" + tex, "uv": [0, 0, w, h]}
    return {"name": name, "from": a, "to": b, "rotationOrigin": a, "faces": faces, **extra}


def sluice():
    # The trough runs along z and slopes down to the north, where the gravel leaves.
    trough = [box("floor", [2, 0, 0], [14, 1, 16], "wood"),
              box("sideWest", [1, 0, 0], [2, 6, 16], "wood"),
              box("sideEast", [14, 0, 0], [15, 6, 16], "wood"),
              box("cloth", [2, 1, 0.5], [14, 1.2, 15.5], "cloth")]
    trough += [box(f"riffle{i}", [2, 1.2, z], [14, 2.4, z + 1], "wood") for i, z in enumerate((2, 5, 8, 11))]
    slope = {"name": "trough", "from": [0, 5, 0], "to": [0, 5, 0], "rotationOrigin": [8, 5, 8], "rotationX": -12,
             "faces": {}, "children": trough}
    legs = [box(f"leg{i}", [x, 0, z], [x + 2, h, z + 2], "wood")
            for i, (x, z, h) in enumerate(((1, 1, 5), (13, 1, 5), (1, 13, 8), (13, 13, 8)))]
    hopper = [box("hopperWest", [0, 8, 11], [1, 12, 16], "wood"), box("hopperEast", [15, 8, 11], [16, 12, 16], "wood"),
              box("hopperBack", [1, 8, 15], [15, 12, 16], "wood"), box("hopperFront", [1, 9.5, 11], [15, 12, 12], "wood")]
    shape = {"textureWidth": 16, "textureHeight": 16,
             "textures": {"wood": "game:block/wood/planks/generic", "cloth": "game:block/cloth/linen/plain"},
             "elements": legs + [slope] + hopper}
    json.dump(shape, open("assets/riverpanning/shapes/block/sluicebox.json", "w"), indent="\t")


def pebbles(size=32, seed=7):
    """Scattered light and dark pebbles, clear elsewhere, tiling on all sides."""
    rnd = random.Random(seed)
    px = [[(0, 0, 0, 0)] * size for _ in range(size)]
    for _ in range(26):
        cx, cy, r = rnd.randrange(size), rnd.randrange(size), rnd.choice((1, 1.5, 2, 2.6))
        base = rnd.choice(((205, 200, 188), (150, 146, 138), (96, 94, 92), (178, 150, 120)))
        for dy in range(-3, 4):
            for dx in range(-3, 4):
                if dx * dx + dy * dy > r * r:
                    continue
                shade = 14 * (-dy - dx) / r
                px[(cy + dy) % size][(cx + dx) % size] = tuple(max(0, min(255, int(c + shade))) for c in base) + (205,)
    raw = b"".join(b"\0" + bytes(c for p in row for c in p) for row in px)
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)) + \
        chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")
    open("assets/riverpanning/textures/block/barpebbles.png", "wb").write(png)


sluice()
pebbles()


def lang():
    """One name per rock, because the game does not fill in names for wildcards."""
    path = "assets/riverpanning/lang/en.json"
    names = json.load(open(path))
    names = {k: v for k, v in names.items() if not k.startswith("block-bargravel-")}
    rocks = ["andesite", "chalk", "chert", "conglomerate", "limestone", "claystone", "granite", "sandstone", "shale",
             "basalt", "peridotite", "phyllite", "slate", "bauxite"]
    names.update({f"block-bargravel-{r}-*": f"River bar gravel ({r})" for r in rocks})
    json.dump(names, open(path, "w"), indent="\t", ensure_ascii=False)


lang()

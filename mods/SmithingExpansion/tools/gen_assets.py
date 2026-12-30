"""Writes the shapes and the per-metal item files of the Smithing Expansion.

Shape units are 1/16 block. Machines are modelled with the work leaving to the north and the axle along X.
Parts under "spinning" in the block file are modelled around the block's centre and moved to their own axis
by FormingMachineRenderer.
"""
import json
import os
import random
import struct
import zlib

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets", "smithingexpansion")
WOOD = "game:block/wood/planks/generic"
IRON = "game:block/metal/sheet-plain/iron2"

# Vanilla's rod metals and their melting points.
METALS = {
    "copper": 1084, "tinbronze": 950, "bismuthbronze": 850, "blackbronze": 1020, "gold": 1063, "silver": 961,
    "iron": 1482, "meteoriciron": 1476, "steel": 1502, "cupronickel": 1171, "electrum": 1010,
}
# Metals vanilla has chain for.
CHAIN_METALS = [m for m in METALS if m not in ("cupronickel", "electrum")]
QUENCHED_METALS = ["iron", "meteoriciron", "steel"]
NAMES = {"tinbronze": "tin bronze", "bismuthbronze": "bismuth bronze", "blackbronze": "black bronze", "meteoriciron": "meteoric iron"}


def box(name, a, b, texture="wood", axis=None, angle=0, origin=(8, 8, 8)):
    dx, dy, dz = (round(b[i] - a[i], 3) for i in range(3))
    sizes = {"north": (dx, dy), "south": (dx, dy), "east": (dz, dy), "west": (dz, dy), "up": (dx, dz), "down": (dx, dz)}
    element = {
        "name": name,
        "from": list(a),
        "to": list(b),
        "faces": {f: {"texture": "#" + texture, "uv": [0, 0, min(u, 16), min(v, 16)]} for f, (u, v) in sizes.items()},
    }
    if angle:
        element["rotationOrigin"] = list(origin)
        element["rotation" + axis] = angle
    return element


def mirrored(name, a, b, **kw):
    return [box(name + "L", a, b, **kw), box(name + "R", (16 - b[0], a[1], a[2]), (16 - a[0], b[1], b[2]), **kw)]


def cylinder(name, x1, x2, radius, texture="wood"):
    """An eight-sided bar along X: a flat and an upright box, and the same two again turned by 45 degrees."""
    h = round(radius * 0.4142, 3)
    parts = []
    for i, (dy, dz, angle) in enumerate(((h, radius, 0), (radius, h, 0), (h, radius, 45), (radius, h, 45))):
        inset = i * 0.01  # keeps the end faces from flickering
        parts.append(box(f"{name}{i}", (x1 + inset, 8 - dy, 8 - dz), (x2 - inset, 8 + dy, 8 + dz), texture, axis="X", angle=angle))
    return parts


def moved(parts, y):
    """The parts with their axis at height y instead of the middle of the block."""
    out = []
    for p in parts:
        p = dict(p, **{k: [p[k][0], p[k][1] + y - 8, p[k][2]] for k in ("from", "to")})
        if "rotationOrigin" in p:
            p["rotationOrigin"] = [8, y, 8]
        out.append(p)
    return out


def axle():
    return mirrored("Axle", (0, 6.5, 6.5), (1.5, 9.5, 9.5))


# Rolling mill: two iron rolls of radius 2.4, the lower one on the axle, 0.2 apart.
ROLL_Y = (8, 13)


def roll():
    return cylinder("Roll", 3.5, 12.5, 2.4, "metal") + cylinder("Neck", 1.5, 14.5, 1, "metal")


def mill_frame():
    parts = mirrored("Sill", (1, 0, 1), (4, 2, 15))
    for tag, z1, z2 in (("Front", 3.5, 5.2), ("Back", 10.8, 12.5)):
        parts += mirrored("Post" + tag, (1.5, 2, z1), (3.5, 15.9, z2))
    parts += mirrored("Cap", (1.5, 15, 5.2), (3.5, 15.9, 10.8), texture="metal")
    parts.append(box("Tie", (3.5, 0.5, 6.5), (12.5, 1.5, 9.5)))
    for tag, z1, z2 in (("Front", 0, 5), ("Back", 11, 16)):
        parts.append(box("Table" + tag, (3.5, 9.6, z1), (12.5, 10.3, z2), "metal"))
    for tag, z1, z2 in (("Front", 0.5, 1.5), ("Back", 14.5, 15.5)):
        parts += mirrored("Leg" + tag, (3.5, 0, z1), (4.5, 9.6, z2))
    return parts


# Wire drawing bench: the reel on the axle pulls wire through a draw plate at the back.
def reel():
    parts = cylinder("Drum", 5, 11, 3)
    parts += cylinder("RimL", 4.4, 5, 4.4) + cylinder("RimR", 11, 11.6, 4.4)
    parts += cylinder("Wire", 6.5, 9.5, 3.3, "metal")
    parts += cylinder("Shaft", 1.5, 14.2, 0.8)
    parts.append(box("CrankArm", (14.2, 7.4, 7.4), (14.9, 12, 8.6), "metal"))
    parts.append(box("CrankGrip", (14.9, 11, 7.5), (15.9, 12, 8.5)))
    return parts


def bench_frame():
    parts = mirrored("Sill", (2, 0, 1), (3.8, 1.5, 15))
    parts += mirrored("Post", (2, 1.5, 7), (3.8, 9.5, 9))
    for tag, z1, z2 in (("Front", 1.5, 3), ("Back", 11.5, 13)):
        parts.append(box("Tie" + tag, (3.8, 0.3, z1), (12.2, 1.3, z2)))
    parts += mirrored("PlatePost", (4.5, 1.3, 13.2), (6, 13.5, 14.8))
    parts.append(box("DrawPlate", (4.5, 9.5, 13.6), (11.5, 12.8, 14.4), "metal"))
    parts.append(box("WireIn", (7.8, 11, 8), (8.2, 11.4, 16), "metal"))
    return parts


def coil():
    """A coil of wire lying flat, eight-sided."""
    parts = []
    for ring, (r, y) in enumerate(((4, 0), (3.6, 0.7), (4, 1.4))):
        half = r * 0.42
        for a in (0, 45, 90, 135):
            for tag, z in (("a", 8 - r), ("b", 8 + r - 0.7)):
                parts.append(box(f"Coil{ring}{a}{tag}", (8 - half, y, z), (8 + half, y + 0.7, z + 0.7), "metal", axis="Y", angle=a, origin=(8, 0, 8)))
    return parts


def rings():
    parts = []
    for i, (x, z) in enumerate(((5, 5), (8.2, 6), (6, 8.6), (9.4, 9.2))):
        y = 0.1 + i * 0.05
        t, s, h = 0.5, 2.4, 0.5
        parts.append(box(f"Ring{i}n", (x, y, z), (x + s, y + h, z + t), "metal"))
        parts.append(box(f"Ring{i}s", (x, y, z + s - t), (x + s, y + h, z + s), "metal"))
        parts.append(box(f"Ring{i}w", (x, y, z + t), (x + t, y + h, z + s - t), "metal"))
        parts.append(box(f"Ring{i}e", (x + s - t, y, z + t), (x + s, y + h, z + s - t), "metal"))
    return parts


def shards():
    return [
        box("ShardA", (4, 0, 6), (7.5, 1.3, 9.5), "metal", axis="Y", angle=12, origin=(6, 0, 8)),
        box("ShardB", (8, 0, 5.5), (11.8, 1.2, 8), "metal", axis="Y", angle=-20, origin=(10, 0, 7)),
        box("ShardC", (7.6, 0, 9), (10.6, 1, 11), "metal", axis="Y", angle=35, origin=(9, 0, 10)),
        box("ShardD", (5, 0, 10.6), (6.6, 0.7, 11.8), "metal", axis="Y", angle=-10, origin=(6, 0, 11)),
    ]


# Blast furnace: a hearth with the tap hole to the north, and shaft blocks on top. Finery: an open hearth.
def band(y, texture="metal"):
    """An iron band around a block, just proud of the masonry."""
    return [
        box("BandN", (0, y, 0), (16, y + 1.5, 0.5), texture), box("BandS", (0, y, 15.5), (16, y + 1.5, 16), texture),
        box("BandW", (0, y, 0.5), (0.5, y + 1.5, 15.5), texture), box("BandE", (15.5, y, 0.5), (16, y + 1.5, 15.5), texture),
    ]


def hearth():
    return mirrored("Side", (0.5, 0, 0.5), (4.5, 16, 15.5), texture="brick") + [
        box("Back", (4.5, 0, 11.5), (11.5, 16, 15.5), "brick"),
        box("Sill", (4.5, 0, 0.5), (11.5, 2, 11.5), "brick"),
        box("Lintel", (4.5, 8, 0.5), (11.5, 16, 4.5), "brick"),
        box("Fire", (4.5, 2, 3), (11.5, 5, 11.5), "fire"),
        box("Spout", (6.5, 1.5, 0), (9.5, 2.5, 3), "metal"),
    ] + band(12)


def shaft():
    return mirrored("Side", (0.5, 0, 0.5), (4, 16, 15.5), texture="brick") + [
        box("Front", (4, 0, 0.5), (12, 16, 4), "brick"), box("Back", (4, 0, 12), (12, 16, 15.5), "brick"),
    ] + band(7)


def finery():
    return [
        box("Base", (0, 0, 0), (16, 9, 16), "brick"),
        box("Fire", (3, 9, 1), (13, 10.5, 13), "fire"),
        box("Back", (0, 9, 13), (16, 16, 16), "brick"),
        box("Tuyere", (7, 11, 11), (9, 13, 13), "metal"),
    ] + mirrored("Side", (0, 9, 0), (3, 13, 13), texture="brick") + mirrored("Cap", (0, 13, 0), (3, 13.6, 13), texture="metal")


def pig():
    return [box("Pig", (5, 0, 3), (11, 2, 13), "metal"), box("Ridge", (6, 2, 3.7), (10, 2.8, 12.3), "metal")]


def lumps():
    return [
        box("LumpA", (4, 0, 5), (8, 2.4, 9), "metal", axis="Y", angle=15, origin=(6, 0, 7)),
        box("LumpB", (8.5, 0, 6.5), (11.5, 1.7, 10), "metal", axis="Y", angle=-25, origin=(10, 0, 8)),
        box("LumpC", (6, 0, 9.5), (8.6, 1.3, 12), "metal", axis="Y", angle=40, origin=(7, 0, 11)),
    ]


def texture(name, pixel, size=32):
    """Writes a small square PNG; pixel(x, y, rand) gives (r, g, b)."""
    rand = random.Random(name)
    raw = b"".join(b"\0" + b"".join(bytes(max(0, min(255, int(c))) for c in pixel(x, y, rand)) for x in range(size)) for y in range(size))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    path = os.path.join(ROOT, "textures", name + ".png")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def grain(color, amount):
    def pixel(x, y, rand):
        n = rand.uniform(-amount, amount)
        return [c + n for c in color]
    return pixel


def bricks(color, mortar):
    """Running bond, bricks 16 by 8 pixels."""
    tone = random.Random(str(color))
    shades = {(row, col): tone.uniform(-14, 14) for row in range(4) for col in range(2)}

    def pixel(x, y, rand):
        row = y // 8
        sx = (x + (8 if row % 2 else 0)) % 32
        if y % 8 == 7 or sx % 16 == 15:
            return [c + rand.uniform(-6, 6) for c in mortar]
        n = shades[row, sx // 16] + rand.uniform(-7, 7) + (6 if y % 8 == 0 else 0)
        return [c + n for c in color]
    return pixel


def coals(hot):
    def pixel(x, y, rand):
        n = rand.random()
        if hot:
            return (255, 110 + 110 * n, 20 + 60 * n * n) if n > 0.35 else (150 + 60 * n, 45, 15)
        return [38 + 26 * n] * 3
    return pixel


def dump(path, data):
    path = os.path.join(ROOT, *path.split("/"))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", newline="\n") as f:
        json.dump(data, f, indent=1)
        f.write("\n")


def shape(path, elements, textures=None):
    dump("shapes/" + path + ".json", {"textureWidth": 16, "textureHeight": 16, "textures": textures or {"wood": WOOD, "metal": IRON}, "elements": elements})


def melts(code, per_ingot, metals):
    return {
        f"{code}-{m}": {
            "meltingPoint": METALS[m], "meltingDuration": 30, "smeltedRatio": per_ingot,
            "smeltedStack": {"type": "item", "code": "game:ingot-" + m, "stacksize": 1},
        } for m in metals
    }


def item(code, metals, stack, scale, **extra):
    dump(f"itemtypes/{code}.json", {
        "code": code,
        "variantgroups": [{"code": "metal", "states": list(metals)}],
        "shape": {"base": "smithingexpansion:item/" + code},
        "textures": {"metal": {"base": "game:block/metal/ingot/{metal}"}},
        "creativeinventory": {"general": ["*"], "items": ["*"]},
        "maxstacksize": stack,
        "storageFlags": 5,
        "materialDensity": 7800,
        "behaviors": [{"name": "GroundStorable", "properties": {"layout": "Quadrants", "collisionBox": {"x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.125, "z2": 1}}}],
        "guiTransform": {"rotation": {"x": 149, "y": -36, "z": 0}, "origin": {"x": 0.5, "y": 0.05, "z": 0.5}, "scale": scale},
        "groundTransform": {"origin": {"x": 0.5, "y": 0, "z": 0.5}, "scale": 3},
        "tpHandTransform": {"translation": {"x": -0.9, "y": -0.1, "z": -0.6}, "scale": 0.7},
        **extra,
    })


if __name__ == "__main__":
    shape("block/machine-axle", axle())
    shape("block/rollingmill-frame", mill_frame())
    shape("block/rollingmill-roll", roll())
    shape("block/rollingmill", mill_frame() + axle() + moved(roll(), ROLL_Y[0]) + moved(roll(), ROLL_Y[1]))
    shape("block/drawbench-frame", bench_frame())
    shape("block/drawbench-reel", reel())
    shape("block/drawbench", bench_frame() + axle() + reel())

    metal_only = {"metal": "game:block/metal/ingot/iron"}
    shape("item/wire", coil(), metal_only)
    shape("item/mailrings", rings(), metal_only)
    shape("item/shatteredhead", shards(), metal_only)

    texture("block/furnacebrick", bricks((150, 126, 98), (92, 82, 70)))
    texture("block/slagbrick", bricks((74, 84, 88), (50, 54, 56)))
    texture("block/coals-lit", coals(True))
    texture("block/coals-cold", coals(False))
    texture("item/castiron", grain((66, 66, 70), 9))
    texture("item/slag", grain((62, 74, 76), 16))
    masonry = {"brick": "smithingexpansion:block/furnacebrick", "metal": IRON, "fire": "smithingexpansion:block/coals-cold"}
    shape("block/blastfurnace", hearth(), masonry)
    shape("block/blastfurnaceshaft", shaft(), masonry)
    shape("block/fineryforge", finery(), masonry)
    shape("item/castiron", pig(), {"metal": "smithingexpansion:item/castiron"})
    shape("item/slag", lumps(), {"metal": "smithingexpansion:item/slag"})

    handbook = lambda code: {"handbook": {"groupBy": [code + "-*"]}}
    item("wire", METALS, 64, 2.6, attributes=handbook("wire"), combustiblePropsByType=melts("wire", 4, METALS))
    item("mailrings", CHAIN_METALS, 128, 3, attributes=handbook("mailrings"), combustiblePropsByType=melts("mailrings", 16, CHAIN_METALS))
    item("shatteredhead", QUENCHED_METALS, 4, 3, **{"class": "SmithingExpansion.ShatteredHead"},
         attributes=dict(handbook("shatteredhead"), forgable=True))

    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "en-base.json"), encoding="utf-8") as f:
        lang = json.load(f)
    for code, text, metals in (("wire", "{} wire", METALS), ("mailrings", "{} mail rings", CHAIN_METALS), ("shatteredhead", "Shattered head ({})", QUENCHED_METALS)):
        for m in metals:
            name = text.format(NAMES.get(m, m))
            lang[f"item-{code}-{m}"] = name[0].upper() + name[1:]
    dump("lang/en.json", lang)

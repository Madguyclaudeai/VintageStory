"""Writes the shapes and the per-metal item files of the Smithing Expansion.

Shape units are 1/16 block. Machines are modelled with the work leaving to the north and the axle along X.
Parts under "spinning" in the block file are modelled around the block's centre and moved to their own axis
by FormingMachineRenderer.
"""
import json
import os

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

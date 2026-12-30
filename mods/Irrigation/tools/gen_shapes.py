#!/usr/bin/env python3
"""Generates every shape of the Irrigation mod (run from anywhere; writes into assets/irrigation/shapes/block)."""
import json, math, os

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets", "irrigation", "shapes", "block")
SIDES = "nesw"
CONNS = ["none"] + ["".join(s for i, s in enumerate(SIDES) if m >> i & 1) for m in range(1, 16)]


def box(name, a, b, tex, skip=(), tint=False, rot=None, only=None):
    """One element from corner a to corner b. UVs follow the element's position so textures line up between boxes."""
    x0, y0, z0 = a
    x1, y1, z1 = b

    def uv(u0, u1, v0, v1):
        w, h = min(16, u1 - u0), min(16, v1 - v0)
        u, v = u0 % 16, v0 % 16
        if u + w > 16: u = 16 - w
        if v + h > 16: v = 16 - h
        return [round(c, 3) for c in (u, v, u + w, v + h)]

    uvs = {
        "north": uv(16 - x1, 16 - x0, 16 - y1, 16 - y0), "south": uv(x0, x1, 16 - y1, 16 - y0),
        "east": uv(16 - z1, 16 - z0, 16 - y1, 16 - y0), "west": uv(z0, z1, 16 - y1, 16 - y0),
        "up": uv(x0, x1, z0, z1), "down": uv(x0, x1, z0, z1),
    }
    faces = {}
    for f, c in uvs.items():
        if f in skip or (only and f not in only): continue
        faces[f] = {"texture": "#" + (tex if isinstance(tex, str) else tex.get(f, tex["all"])), "uv": c}
    e = {"name": name, "from": [round(c, 3) for c in a], "to": [round(c, 3) for c in b], "faces": faces}
    if tint:
        e["climateColorMap"] = "climateWaterTint"
        e["renderPass"] = 3
    if rot:
        e["rotationOrigin"] = rot[0]
        e[rot[1]] = rot[2]
    return e


def write(path, elements, textures):
    p = os.path.join(OUT, path + ".json")
    os.makedirs(os.path.dirname(p), exist_ok=True)
    json.dump({"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}, open(p, "w"), indent=1)


def water(conn, lo, hi, y):
    """Flat water surface: the middle, plus an arm out to every connected edge."""
    r = [("wm", (lo, lo), (hi, hi))]
    if "n" in conn: r.append(("wn", (lo, 0), (hi, lo)))
    if "s" in conn: r.append(("ws", (lo, hi), (hi, 16)))
    if "w" in conn: r.append(("ww", (0, lo), (lo, hi)))
    if "e" in conn: r.append(("we", (hi, lo), (16, hi)))
    return [box(n, (a[0], y, a[1]), (b[0], y, b[1]), "water", tint=True, only=("up",)) for n, a, b in r]


SOIL = {"soil": "game:block/soil/fertmedium", "floor": "game:block/soil/fertmedium", "water": "game:block/liquid/water"}
WOOD = {"wood": "game:block/wood/planks/generic", "water": "game:block/liquid/water"}
WATER_Y = 12.5


def ditch(conn):
    top = 15
    e = [box("floor", (0, 0, 0), (16, 8, 16), {"all": "soil", "up": "floor"})]
    for n, x, z in (("nw", 0, 0), ("ne", 12, 0), ("sw", 0, 12), ("se", 12, 12)):
        e.append(box("corner-" + n, (x, 8, z), (x + 4, top, z + 4), "soil", skip=("down",)))
    banks = {"n": ((4, 0), (12, 4)), "s": ((4, 12), (12, 16)), "w": ((0, 4), (4, 12)), "e": ((12, 4), (16, 12))}
    for s, (a, b) in banks.items():
        if s not in conn:
            e.append(box("bank-" + s, (a[0], 8, a[1]), (b[0], top, b[1]), "soil", skip=("down",)))
    return e


def aqueduct(conn):
    top, fl = 15, 7
    e = [box("floor", (3, fl, 3), (13, fl + 2, 13), "wood")]
    for n, x, z in (("nw", 3, 3), ("ne", 11, 3), ("sw", 3, 11), ("se", 11, 11)):
        e.append(box("post-" + n, (x, fl + 2, z), (x + 2, top, z + 2), "wood", skip=("down",)))
    walls = {"n": ((5, 3), (11, 5)), "s": ((5, 11), (11, 13)), "w": ((3, 5), (5, 11)), "e": ((11, 5), (13, 11))}
    arms = {"n": ((3, 0), (13, 3)), "s": ((3, 13), (13, 16)), "w": ((0, 3), (3, 13)), "e": ((13, 3), (16, 13))}
    for s in SIDES:
        if s not in conn:
            a, b = walls[s]
            e.append(box("wall-" + s, (a[0], fl + 2, a[1]), (b[0], top, b[1]), "wood", skip=("down",)))
            continue
        a, b = arms[s]
        e.append(box("arm-" + s, (a[0], fl, a[1]), (b[0], fl + 2, b[1]), "wood"))
        for k in (0, 1):
            if s in "ns": p, q = (3 + 8 * k, a[1]), (5 + 8 * k, b[1])
            else: p, q = (a[0], 3 + 8 * k), (b[0], 5 + 8 * k)
            e.append(box("arm-%s-wall%d" % (s, k), (p[0], fl + 2, p[1]), (q[0], top, q[1]), "wood", skip=("down",)))
    return e


for c in CONNS:
    write("ditch/dry-" + c, ditch(c), SOIL)
    write("ditch/wet-" + c, ditch(c) + water(c, 4, 12, WATER_Y), SOIL)
    write("aqueduct/dry-" + c, aqueduct(c), WOOD)
    write("aqueduct/wet-" + c, aqueduct(c) + water(c, 5, 11, WATER_Y), WOOD)

# Gate, channel running north-south.
gate = [
    box("floor", (0, 0, 0), (16, 8, 16), "wood"),
    box("side-w", (0, 8, 0), (4, 15, 16), "wood", skip=("down",)),
    box("side-e", (12, 8, 0), (16, 15, 16), "wood", skip=("down",)),
    box("post-w", (2, 15, 6.5), (4, 24, 9.5), "wood", skip=("down",)),
    box("post-e", (12, 15, 6.5), (14, 24, 9.5), "wood", skip=("down",)),
    box("beam", (2, 24, 6.5), (14, 26, 9.5), "wood"),
]
closed = [box("panel", (4, 8, 7.25), (12, 15.5, 8.75), "wood"), box("handle", (7, 15.5, 7.5), (9, 24, 8.5), "wood")]
opened = [box("panel", (4, 16, 7.25), (12, 23.5, 8.75), "wood"), box("handle", (7, 26, 7.5), (9, 31, 8.5), "wood")]
write("ditchgate/closed-dry", gate + closed, WOOD)
write("ditchgate/open-dry", gate + opened, WOOD)
write("ditchgate/open-wet", gate + opened + water("ns", 4, 12, WATER_Y), WOOD)

# Paddy water: one sheet just above farmland (15/16 high).
write("paddywater", [box("sheet", (0, 15.6, 0), (16, 15.6, 16), "water", tint=True, only=("up",))], {"water": "game:block/liquid/water"})

# Noria: axle along x, wheel in the y-z plane, turning about the block centre. Reaches 2.2 blocks from the axle.
O = [8, 8, 8]
hub = [box("axle", (-4, 5.5, 5.5), (20, 10.5, 10.5), "wood")]
write("noria-hub", hub, WOOD)
wheel = []
half = round(33.5 * math.tan(math.radians(11.25)), 3)
for k in range(16):
    r = (O, "rotationX", k * 22.5)
    wheel.append(box("rim%d" % k, (5, 40, 8 - half), (11, 42, 8 + half), "wood", rot=r))
    if k % 2 == 0:
        wheel.append(box("spoke%d" % k, (7, 10, 7), (9, 40, 9), "wood", rot=r))
        wheel.append(box("paddle%d" % k, (5, 34, 7.5), (11, 43, 8.5), "wood", rot=r))
    else:
        for n, x in (("l", 1), ("r", 11)):
            wheel.append(box("bucket%d%s" % (k, n), (x, 36, 5), (x + 4, 42, 11), "wood", rot=r))
write("noria-wheel", wheel, WOOD)
write("noria-full", hub + wheel, WOOD)

# Water screw: a square wooden pipe and a spiral of slats round a shaft. The ported top opens north.
def hull(port):
    e = [box("s", (2, 0, 13), (14, 16, 14), "wood"), box("w", (2, 0, 3), (3, 16, 13), "wood"), box("e", (13, 0, 3), (14, 16, 13), "wood")]
    if not port:
        return e + [box("n", (2, 0, 2), (14, 16, 3), "wood")]
    return e + [
        box("n-low", (2, 0, 2), (14, 8, 3), "wood"), box("n-high", (2, 15, 2), (14, 16, 3), "wood"),
        box("n-l", (2, 8, 2), (4, 15, 3), "wood"), box("n-r", (12, 8, 2), (14, 15, 3), "wood"),
        box("spout", (4, 7, 0), (12, 8, 2), "wood"), box("spout-l", (3, 7, 0), (4, 13, 2), "wood"), box("spout-r", (12, 7, 0), (13, 13, 2), "wood"),
    ]


shaft = [box("shaft", (7, 0, 7), (9, 16, 9), "wood")]
for k in range(16):
    shaft.append(box("slat%d" % k, (8.9, k, 7), (12.6, k + 1, 9), "wood", rot=(O, "rotationY", k * 22.5)))
for t, port in (("straight", False), ("ported", True)):
    write("waterscrew/%s-hull" % t, hull(port), WOOD)
    write("waterscrew/%s-shaft" % t, shaft, WOOD)
    write("waterscrew/%s-full" % t, hull(port) + shaft, WOOD)
print("shapes written to", os.path.normpath(OUT))

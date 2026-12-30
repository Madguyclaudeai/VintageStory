"""Writes the sawmill's shapes. Timber leaves to the north, the axle runs along X.

Units are 1/16 block. The pin sits STROKE from the axle and slides in the sash's yoke, so the sash's
height is exactly STROKE * cos(angle) (see SawmillRenderer.Stroke).

  sawmill.json        everything, for the inventory
  sawmill-frame.json  the still parts
  sawmill-crank.json  turns with the axle (drawn by the mechanical power renderer)
  sawmill-sash.json   slides up and down (drawn by SawmillRenderer)
"""
import json
import os

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets", "sawmill", "shapes", "block")
STROKE = 1.5
TEXTURES = {
    "wood": "game:block/wood/planks/generic",
    "metal": "game:block/metal/sheet-plain/tinbronze2",
}


def box(name, a, b, texture="wood", rotate_x=0):
    dx, dy, dz = (round(b[i] - a[i], 3) for i in range(3))
    sizes = {"north": (dx, dy), "south": (dx, dy), "east": (dz, dy), "west": (dz, dy), "up": (dx, dz), "down": (dx, dz)}
    element = {
        "name": name,
        "from": list(a),
        "to": list(b),
        "faces": {f: {"texture": "#" + texture, "uv": [0, 0, u, v]} for f, (u, v) in sizes.items()},
    }
    if rotate_x:
        element["rotationOrigin"] = [8, 8, 8]
        element["rotationX"] = rotate_x
    return element


def mirrored(name, a, b, **kw):
    """The box and its mirror image across the blade."""
    return [box(name + "L", a, b, **kw), box(name + "R", (16 - b[0], a[1], a[2]), (16 - a[0], b[1], b[2]), **kw)]


def frame():
    parts = mirrored("Sill", (3, 0, 0), (5, 2, 16))
    parts += mirrored("BearingFoot", (0.5, 0, 6), (3, 1.5, 10))
    parts += mirrored("Bearing", (0.5, 1.5, 7), (1.5, 6.5, 9))
    for tag, z1, z2 in (("Front", 4, 5.5), ("Back", 10.5, 12)):
        parts += mirrored("Post" + tag, (3, 2, z1), (5, 14.5, z2))
        parts.append(box("Beam" + tag, (3, 14.5, z1), (13, 16, z2)))
    for tag, z1, z2 in (("Front", 1, 2.5), ("Back", 13.5, 15)):
        parts.append(box("Sleeper" + tag, (3, 2, z1), (13, 3, z2)))
    for tag, z1, z2 in (("Front", 0, 6.5), ("Back", 9.5, 16)):
        parts += mirrored("Bed" + tag, (6, 3, z1), (7, 4, z2))
    return parts


def crank():
    parts = mirrored("Axle", (0, 6.5, 6.5), (1.5, 9.5, 9.5))
    for angle in (0, 45):  # two crossed bars and a hub read as a wheel at this size
        parts += mirrored(f"Wheel{angle}A", (1.5, 4, 6.5), (2.5, 12, 9.5), rotate_x=angle)
        parts += mirrored(f"Wheel{angle}B", (1.52, 6.5, 4), (2.48, 9.5, 12), rotate_x=angle)
    parts += mirrored("Pin", (2.5, 8 + STROKE - 0.5, 7.5), (5.5, 8 + STROKE + 0.5, 8.5), texture="metal")
    return parts


def sash():
    parts = mirrored("Stile", (5, 1.5, 7.25), (6, 14, 8.75))
    parts += mirrored("Yoke", (4.5, 7, 5.5), (5.4, 9, 10.5))
    parts.append(box("RailBottom", (6, 1.5, 7.25), (10, 2.5, 8.75)))
    parts.append(box("RailTop", (6, 13, 7.25), (10, 14, 8.75)))
    parts.append(box("Blade", (7.75, 2.5, 7), (8.25, 13, 9), texture="metal"))
    return parts


def lift(parts, by):
    return [dict(p, **{"from": [p["from"][0], p["from"][1] + by, p["from"][2]], "to": [p["to"][0], p["to"][1] + by, p["to"][2]]}) for p in parts]


def write(name, elements):
    shape = {"textureWidth": 16, "textureHeight": 16, "textures": TEXTURES, "elements": elements}
    with open(os.path.join(OUT, name + ".json"), "w", newline="\n") as f:
        json.dump(shape, f, indent=1)
        f.write("\n")


if __name__ == "__main__":
    write("sawmill-frame", frame())
    write("sawmill-crank", crank())
    write("sawmill-sash", sash())
    write("sawmill", frame() + crank() + lift(sash(), STROKE))

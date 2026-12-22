"""Writes the machines' shapes and the patterned cloth textures (needs Pillow).

Shapes are in 1/16 block. Each machine has a still part (the placed block), a moving part and its
threads (both drawn by TextileMachineRenderer), and a complete one for the inventory.
Both moving parts turn around the X axis through the pivot in the block's "moving" attribute.
"""
import json
import os
import random

from PIL import Image

ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets", "industrymachines")
WOOD = "game:block/wood/planks/generic"

WHEEL = (8, 10.5, 10)
RADIUS = 5
BEATER = (8, 1, 10)

COLORS = {
    "blue": (58, 100, 142), "red": (150, 46, 40), "yellow": (204, 164, 58), "green": (84, 118, 62),
    "purple": (106, 66, 122), "pink": (202, 128, 142), "orange": (196, 108, 46), "brown": (104, 72, 48),
    "gray": (118, 116, 112), "black": (46, 44, 46),
}
GROUND = (206, 192, 172)
SIZE = 32


def box(name, a, b, texture="wood", rotate_x=0, origin=None):
    dx, dy, dz = (round(b[i] - a[i], 3) for i in range(3))
    sizes = {"north": (dx, dy), "south": (dx, dy), "east": (dz, dy), "west": (dz, dy), "up": (dx, dz), "down": (dx, dz)}
    element = {
        "name": name,
        "from": [round(v, 3) for v in a],
        "to": [round(v, 3) for v in b],
        "faces": {f: {"texture": "#" + texture, "uv": [0, 0, min(u, 16), min(v, 16)]} for f, (u, v) in sizes.items()},
    }
    if rotate_x:
        element["rotationOrigin"] = list(origin)
        element["rotationX"] = rotate_x
    return element


def pair(name, a, b, **kw):
    """The box and its mirror image, left and right."""
    return [box(name + "L", a, b, **kw), box(name + "R", (16 - b[0], a[1], a[2]), (16 - a[0], b[1], b[2]), **kw)]


def wheel_frame():
    parts = pair("Rail", (5, 5, 1), (6.5, 6.5, 15.5))
    parts += [box("CrossFront", (6.5, 5, 1), (9.5, 6.5, 4)), box("CrossBack", (6.5, 5, 15), (9.5, 6.4, 15.5))]
    parts += pair("LegFront", (5.2, 0, 1.2), (6.3, 5, 2.3)) + pair("LegBack", (5.2, 0, 14), (6.3, 5, 15.1))
    parts += pair("WheelPost", (5.2, 6.5, 9.3), (6.2, 11.5, 10.7))
    parts += pair("Maiden", (5.6, 6.5, 2), (6.4, 10.5, 2.8))
    parts += [box("Spindle", (4.6, 9.2, 2.2), (11.4, 9.6, 2.6)), box("Bobbin", (7, 8.7, 1.7), (9, 10.1, 3.1))]
    parts += [box("Treadle", (6.5, 0.7, 3), (9.5, 1.2, 12)), box("Distaff", (9.8, 6.5, 3.2), (10.4, 15.5, 3.8))]
    return parts


def wheel():
    x, y, z = WHEEL
    half_side = RADIUS * 0.4142
    parts = [box("Axle", (5, y - 0.4, z - 0.4), (11, y + 0.4, z + 0.4)), box("Hub", (7, y - 1, z - 1), (9, y + 1, z + 1))]
    for i in range(8):
        parts.append(box(f"Rim{i}", (7.3, y + RADIUS - 0.9, z - half_side), (8.7, y + RADIUS, z + half_side), rotate_x=45 * i, origin=WHEEL))
    for i in range(4):
        parts.append(box(f"Spoke{i}", (7.7, y - RADIUS + 0.9, z - 0.25), (8.3, y + RADIUS - 0.9, z + 0.25), rotate_x=45 * i, origin=WHEEL))
    return parts


def wheel_threads():
    return [
        box("Fibre", (9.1, 11, 2.5), (11.1, 15, 4.5), "thread"),
        box("FibreTop", (9.5, 15, 2.9), (10.7, 15.8, 4.1), "thread"),
        box("Wound", (7.3, 8.5, 1.5), (8.7, 10.3, 3.3), "thread"),
    ]


def loom_frame():
    parts = pair("PostBack", (0.5, 0, 1), (2, 9.5, 2.5)) + pair("PostFront", (0.5, 0, 13.5), (2, 9.5, 15))
    parts += pair("PostMiddle", (0.5, 0, 6), (2, 16, 7.5))
    parts += pair("RailTop", (0.7, 5, 2.5), (1.8, 6.5, 13.5)) + pair("RailFoot", (0.7, 0, 2.5), (1.8, 1.2, 13.5))
    parts += [box("Castle", (2, 14.5, 6), (14, 16, 7.5)), box("Stretcher", (2, 1.5, 1.2), (14, 2.7, 2.3))]
    parts += [box("WarpBeam", (2, 7, 1), (14, 8.6, 2.6)), box("ClothBeam", (2, 7, 13.4), (14, 8.6, 15))]
    for tag, z in (("A", 5.4), ("B", 7.7)):
        parts += [box(f"Heddle{tag}Top", (2.4, 11.5, z), (13.6, 12.2, z + 0.5)), box(f"Heddle{tag}Bottom", (2.4, 5, z), (13.6, 5.7, z + 0.5))]
        parts += pair(f"HeddleCord{tag}", (4, 12.2, z + 0.1), (4.3, 14.5, z + 0.4), texture="thread")
    parts += pair("Pedal", (5, 0.4, 5), (6.5, 1, 13))
    return parts


def beater():
    parts = pair("Sword", (2.1, 1, 9.7), (2.9, 12, 10.3))
    parts += [box("Sley", (2.9, 7.2, 9.6), (13.1, 8.2, 10.4)), box("Cap", (2.1, 11, 9.5), (13.9, 12, 10.5))]
    parts += [box(f"Reed{i}", (3.2 + i * 0.96, 8.2, 9.9), (3.5 + i * 0.96, 11, 10.1)) for i in range(11)]
    return parts


def loom_threads():
    parts = [box("Cloth", (3, 8.6, 10.6), (13, 8.8, 14), "thread"), box("Roll", (2.8, 6.7, 13.1), (13.2, 8.9, 15.3), "thread")]
    for i in range(11):
        x = 3.05 + i * 0.96
        parts.append(box(f"Warp{i}", (x, 8.6, 1.8), (x + 0.3, 8.75, 10.6), "thread"))
        z = 5.5 if i % 2 else 7.8
        parts.append(box(f"Heald{i}", (x + 0.05, 5.7, z), (x + 0.25, 11.5, z + 0.2), "thread"))
    return parts


def write_shape(name, elements, thread):
    shape = {"textureWidth": 16, "textureHeight": 16, "textures": {"wood": WOOD, "thread": thread}, "elements": elements}
    with open(os.path.join(ASSETS, "shapes", "block", name + ".json"), "w", newline="\n") as f:
        json.dump(shape, f, indent=1)
        f.write("\n")


# Which thread is on top at x, y: True for the dyed one. Every pattern repeats within the texture.
PATTERNS = {
    "striped": lambda x, y: x % 16 < 8 or x % 16 == 11,
    "checked": lambda x, y: (x % 16 < 8) + (y % 16 < 8) == 2 or ((x % 16 < 8) != (y % 16 < 8) and (x + y) % 2 == 0),
    "diamond": lambda x, y: (abs(x % 16 - 7.5) + abs(y % 16 - 7.5)) % 8 < 4,
    "herringbone": lambda x, y: ((x % 16 if x % 16 < 8 else 15 - x % 16) + y) % 8 < 4,
}


def write_textures():
    folder = os.path.join(ASSETS, "textures", "block", "cloth", "patterned")
    for pattern, dyed in PATTERNS.items():
        for color, rgb in COLORS.items():
            rnd = random.Random(pattern + color)
            image = Image.new("RGBA", (SIZE, SIZE))
            for y in range(SIZE):
                for x in range(SIZE):
                    base = rgb if dyed(x, y) else GROUND
                    # Over and under: neighbouring threads catch the light differently.
                    shade = (6 if (x + y) % 2 else -7) + rnd.randint(-5, 5)
                    image.putpixel((x, y), tuple(max(0, min(255, c + shade)) for c in base) + (255,))
            image.save(os.path.join(folder, f"{pattern}-{color}.png"))


if __name__ == "__main__":
    fibre, linen = "game:block/cloth/wool/white1", "game:block/cloth/linen/normal1"
    write_shape("spinningwheel-frame", wheel_frame(), fibre)
    write_shape("spinningwheel-wheel", wheel(), fibre)
    write_shape("spinningwheel-threads", wheel_threads(), fibre)
    write_shape("spinningwheel", wheel_frame() + wheel() + wheel_threads(), fibre)
    write_shape("loom-frame", loom_frame(), linen)
    write_shape("loom-beater", beater(), linen)
    write_shape("loom-threads", loom_threads(), linen)
    write_shape("loom", loom_frame() + beater() + loom_threads(), linen)
    write_textures()

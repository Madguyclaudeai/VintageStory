"""Writes the mod's shapes and textures. Nothing here is copied from the game.

Shapes are in 1/16 block. Item shapes sit on the ground around (8, 0, 8), about 5 units wide, so they can
all use the transforms the game uses for bread.
"""
import json
import os
import random

from PIL import Image

ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets", "foodandcooking")
SIDES = ("north", "east", "south", "west", "up", "down")


def box(name, a, b, texture, rotate=None, seed=0):
    """A box textured at one pixel per unit. rotate = (x, y, z) degrees around its own middle."""
    dx, dy, dz = (round(b[i] - a[i], 3) for i in range(3))
    sizes = {"north": (dx, dy), "south": (dx, dy), "east": (dz, dy), "west": (dz, dy), "up": (dx, dz), "down": (dx, dz)}
    rng = random.Random(name + str(seed))
    faces = {}
    for side in SIDES:
        w, h = (min(s, 16) for s in sizes[side])
        u, v = (round(rng.uniform(0, 16 - s) * 2) / 2 for s in (w, h))
        faces[side] = {"texture": "#" + texture, "uv": [u, v, round(u + w, 3), round(v + h, 3)]}
    element = {"name": name, "from": list(a), "to": list(b), "faces": faces}
    if rotate:
        element["rotationOrigin"] = [round((a[i] + b[i]) / 2, 3) for i in range(3)]
        for axis, angle in zip("XYZ", rotate):
            if angle:
                element["rotation" + axis] = angle
    return element


def cube(name, x, y, z, w, h, d, texture="food", rotate=None):
    return box(name, (x - w / 2, y, z - d / 2), (x + w / 2, y + h, z + d / 2), texture, rotate)


def pile():
    rng = random.Random(3)
    parts = [cube("Base", 8, 0, 8, 4, 0.75, 4), cube("Middle", 8, 0.75, 8, 2.5, 0.5, 2.5, rotate=(0, 30, 0))]
    for i in range(9):
        r, x, z = 0.9 if i % 2 else 0.6, rng.uniform(6.2, 9.8), rng.uniform(6.2, 9.8)
        near = max(abs(x - 8), abs(z - 8))
        y = 1.1 if near < 1.1 else 0.6 if near < 1.8 else 0
        parts.append(cube(f"Bit{i}", round(x, 2), y, round(z, 2), r, r * 0.8, r, rotate=(0, rng.randrange(0, 90, 15), 0)))
    return parts


def sausage():
    parts = []
    for i, x in enumerate((6.8, 9.2)):
        parts.append(cube(f"Link{i}", x, 0, 8, 1.4, 1.4, 4.4))
        parts.append(cube(f"Front{i}", x, 0.25, 5.5, 0.9, 0.9, 0.6))
        parts.append(cube(f"Back{i}", x, 0.25, 10.5, 0.9, 0.9, 0.6))
    parts.append(cube("Twist", 8, 0.5, 10.7, 2.6, 0.3, 0.3))
    return parts


def dumplings():
    parts = []
    for i, (x, z, turn) in enumerate(((6.7, 6.9, 15), (9.3, 7.2, -30), (7.9, 9.6, 80))):
        parts.append(cube(f"Body{i}", x, 0, z, 2.2, 1.0, 1.5, rotate=(0, turn, 0)))
        parts.append(cube(f"Top{i}", x, 1.0, z, 1.7, 0.35, 0.9, rotate=(0, turn, 0)))
        parts.append(cube(f"Seam{i}", x, 1.35, z, 1.9, 0.3, 0.25, rotate=(0, turn, 0)))
    return parts


def flatbread():
    return [cube("Middle", 8, 0, 8, 5, 0.6, 3.6), cube("Cross", 8, 0.01, 8, 3.6, 0.6, 5),
            cube("Blister1", 7, 0.6, 7.4, 1.2, 0.2, 1), cube("Blister2", 9, 0.6, 8.8, 0.9, 0.2, 1.1)]


def strips():
    return [cube("Strip0", 6.6, 0, 8, 1.1, 0.4, 5), cube("Strip1", 8.1, 0, 7.8, 1.2, 0.45, 4.6, rotate=(0, 6, 0)),
            cube("Strip2", 9.5, 0, 8.1, 1, 0.4, 4.8, rotate=(0, -5, 0))]


def coil():
    parts = []
    for ring, r in enumerate((2.4, 1.4)):
        y = ring * 0.55
        for i, (x, z, w, d) in enumerate(((0, -r, 2 * r, 0.8), (0, r, 2 * r, 0.8), (-r, 0, 0.8, 2 * r), (r, 0, 0.8, 2 * r))):
            parts.append(cube(f"Ring{ring}{i}", 8 + x, y + i * 0.01, 8 + z, w, 0.8, d))
    return parts


def slab():
    return [cube("Slab", 8, 0, 8, 4.4, 1.2, 2.8), cube("End", 5.7, 0.1, 8.1, 0.8, 0.9, 1.8), cube("Side", 8.5, 0.05, 9.6, 2.6, 0.95, 0.7)]


def chunks():
    rng = random.Random(8)
    parts = []
    for i in range(8):
        x, z = 6.2 + (i % 3) * 1.7 + rng.uniform(-0.2, 0.2), 6.3 + (i // 3) * 1.7 + rng.uniform(-0.2, 0.2)
        parts.append(cube(f"Chunk{i}", round(x, 2), 0, round(z, 2), 1.3, 1.0, 1.5, texture="food" if i % 2 else "food2", rotate=(0, rng.randrange(0, 90, 15), 0)))
    return parts


def fried_egg():
    return [cube("White", 8, 0, 8, 4.6, 0.35, 3.6), cube("White2", 8.2, 0.01, 8.1, 3.4, 0.35, 4.6),
            cube("Yolk", 7.8, 0.35, 8, 1.6, 0.6, 1.6, "food2")]


def pancakes():
    parts = [cube(f"Cake{i}", 8 + (i % 2) * 0.3, i * 0.5, 8 - (i % 2) * 0.2, 4.4, 0.45, 4.4, rotate=(0, 25 * i, 0)) for i in range(4)]
    return parts + [cube(f"Topping{i}", x, 2, z, 0.8, 0.5, 0.8, "food2") for i, (x, z) in enumerate(((7.2, 7.6), (8.6, 7.4), (8.1, 8.9)))]


def patty():
    return [cube("Middle", 8, 0, 8, 4.2, 1.1, 3), cube("Cross", 8, 0.01, 8, 3, 1.1, 4.2),
            cube("Char1", 7.4, 1.1, 8, 0.4, 0.1, 2.6, "food2"), cube("Char2", 8.6, 1.1, 8, 0.4, 0.1, 2.6, "food2")]


def skewer():
    """Pieces on a stick along Z."""
    parts = [cube("Stick", 8, 0.7, 8, 0.35, 0.35, 8, "stick")]
    for i in range(5):
        parts.append(cube(f"Piece{i}", 8, 0, 5.6 + i * 1.2, 1.7 if i % 2 else 1.5, 1.6, 1, "food2" if i % 2 else "food", rotate=(0, 0, 12 * (i % 3))))
    return parts


def sauce():
    """A little clay dish of it."""
    parts = [cube("Bottom", 8, 0, 8, 3.4, 0.4, 3.4, "clay"), cube("Sauce", 8, 0.4, 8, 3.6, 0.9, 3.6)]
    for name, x, z, w, d in (("North", 8, 6, 4.4, 0.4), ("South", 8, 10, 4.4, 0.4), ("West", 6, 8, 0.4, 3.6), ("East", 10, 8, 0.4, 3.6)):
        parts.append(cube(name, x, 0.3, z, w, 1.5, d, "clay"))
    return parts


def roasting_stick(pieces):
    """Lies like the game's stick, from hand to tip, so it can use the same transforms. Food sits at the tip."""
    parts = [box("Stick", (0, 0.4, 7.6), (16, 1.2, 8.4), "stick")]
    for i in range(pieces):
        size = 2.6 if i % 2 else 2.9
        parts.append(box(f"Piece{i}", (13.4 - i * 1.7, 0.8 - size / 2, 8 - size / 2), (14.9 - i * 1.7, 0.8 + size / 2, 8 + size / 2), f"piece{i}"))
    for part in parts:
        part["rotationOrigin"] = [8, 0, 8]
        part["rotationY"] = -45
    return parts


def joint():
    return [cube("Meat", 8, 0, 8, 3, 2.4, 4), cube("Bulge", 8, 0.4, 7.9, 3.6, 1.6, 3), cube("Crust", 8, 2.4, 8, 2, 0.3, 3, "food2"),
            cube("Bone", 8, 0.9, 10.8, 0.7, 0.7, 2, "stick")]


ITEMS = {"friedegg": fried_egg, "pancakes": pancakes, "patty": patty, "skewer": skewer, "joint": joint, "pile": pile, "sausage": sausage, "dumplings": dumplings, "flatbread": flatbread, "strips": strips,
         "coil": coil, "slab": slab, "chunks": chunks}


def prep_table():
    parts = [box("Top", (0, 14, 0), (16, 16, 16), "wood")]
    for i, (x, z) in enumerate(((1, 1), (13, 1), (1, 13), (13, 13))):
        parts.append(box(f"Leg{i}", (x, 0, z), (x + 2, 14, z + 2), "wood"))
    parts += [box("Shelf", (1.5, 4, 1.5), (14.5, 5, 14.5), "wood"),
              box("ApronFront", (3, 12, 1.5), (13, 14, 2.5), "wood"), box("ApronBack", (3, 12, 13.5), (13, 14, 14.5), "wood"),
              box("Board", (2, 16, 4), (9, 16.75, 13), "board"),
              box("BowlBase", (11, 16, 9), (14, 16.4, 12), "clay"),
              box("BowlN", (10.6, 16.4, 8.6), (14.4, 18.2, 9.2), "clay"), box("BowlS", (10.6, 16.4, 11.8), (14.4, 18.2, 12.4), "clay"),
              box("BowlW", (10.6, 16.4, 9.2), (11.2, 18.2, 11.8), "clay"), box("BowlE", (13.8, 16.4, 9.2), (14.4, 18.2, 11.8), "clay"),
              box("Jar", (4, 5, 5), (7, 9, 8), "clay"), box("JarLid", (4.5, 9, 5.5), (6.5, 9.5, 7.5), "board"),
              box("Pestle", (12.3, 16.6, 9.6), (12.9, 20, 10.2), "board", rotate=(0, 0, -20))]
    return parts


def hanging_rack():
    """Two end frames and a bar, running along X. Food hangs from the bar in BlockEntityHangingRack."""
    parts = [box("Bar", (0, 14, 7.25), (16, 15.5, 8.75), "wood"), box("Brace", (1.5, 2, 7.5), (14.5, 3, 8.5), "wood")]
    for tag, x in (("L", 0.5), ("R", 14.25)):
        parts.append(box("Front" + tag, (x, -0.2, 5), (x + 1.25, 15.3, 6.25), "wood", rotate=(16, 0, 0)))
        parts.append(box("Back" + tag, (x, -0.2, 9.75), (x + 1.25, 15.3, 11), "wood", rotate=(-16, 0, 0)))
        parts.append(box("Lash" + tag, (x - 0.2, 13.6, 7), (x + 1.45, 15.8, 9), "rope"))
    for i in range(4):
        parts.append(box(f"Hook{i}", (3.05 + i * 3.2, 12.5, 7.85), (3.35 + i * 3.2, 14, 8.15), "rope"))
    return parts


def frying_pan(y=0.0, z=5.5, food=False):
    """An eight sided pan with its middle at (8, y, z) and the handle to the south."""
    # The bottom is cut in strips that follow the slanted corners.
    parts = [box("Base", (3, y, z - 2.5), (13, y + 0.5, z + 2.5), "metal")]
    for i in range(4):
        near, far = 2.5 + i * 0.6, 3.1 + i * 0.6
        half = 7.5 - far
        parts += [box(f"BaseN{i}", (8 - half, y, z - far), (8 + half, y + 0.5, z - near), "metal"),
                  box(f"BaseS{i}", (8 - half, y, z + near), (8 + half, y + 0.5, z + far), "metal")]
    parts += [
             box("RimW", (2.6, y + 0.4, z - 2.5), (3.1, y + 2, z + 2.5), "metal"), box("RimE", (12.9, y + 0.4, z - 2.5), (13.4, y + 2, z + 2.5), "metal"),
             box("RimN", (5.5, y + 0.4, z - 5.4), (10.5, y + 2, z - 4.9), "metal"), box("RimS", (5.5, y + 0.4, z + 4.9), (10.5, y + 2, z + 5.4), "metal")]
    for tag, sx, sz, turn in (("NW", -1, -1, 45), ("NE", 1, -1, -45), ("SW", -1, 1, -45), ("SE", 1, 1, 45)):
        x, zz = 8 + sx * 3.9, z + sz * 3.85
        parts.append(box("Rim" + tag, (x - 2, y + 0.4, zz - 0.25), (x + 2, y + 2, zz + 0.25), "metal", rotate=(0, turn, 0)))
    parts.append(box("Handle", (7.4, y + 1.2, z + 5.2), (8.6, y + 1.8, z + 10.4), "metal"))
    if food:
        for i, (dx, dz, w, d) in enumerate(((-1.9, -1.6, 3.6, 3.2), (2, -1.2, 3, 3.6), (-0.4, 2.2, 4.4, 2.6))):
            parts.append(cube(f"Food{i}", 8 + dx, y + 0.5, z + dz, w, 0.5 + i * 0.1, d, "food" if i != 1 else "food2", rotate=(0, 15 * i, 0)))
    return parts


def spit(y=0.0, bar=True, food=False):
    """A pole along X with a crank and prongs. On a fire the firepit's own pole is used, so only the rest is drawn."""
    parts = [box("Pole", (0.5, y, 7.5), (14.5, y + 1, 8.5), "wood")] if bar else []
    parts += [box("Crank", (14.5, y + 0.1, 7.6), (15.3, y + 0.9, 10.4), "wood"), box("Grip", (15.3, y + 0.1, 9.6), (17, y + 0.9, 10.4), "wood")]
    for tag, x in (("L", 3.6), ("R", 11.6)):
        parts += [box("Lash" + tag, (x - 0.3, y - 0.01 if y else 0, 7.3), (x + 1.1, y + 1.2, 8.7), "rope"), box("Prong" + tag, (x + 0.2, y + 0.3, 6), (x + 0.6, y + 0.7, 10), "wood")]
    if food:
        for i in range(4):
            parts.append(box(f"Food{i}", (4.8 + i * 1.7, y - 1.1, 6.4), (6.3 + i * 1.7, y + 2.1, 9.6), "food2" if i % 2 else "food", rotate=(25 * i, 0, 0)))
    return parts


BLOCK_TEXTURES = {"wood": "game:block/wood/planks/generic", "board": "foodandcooking:item/board",
                  "clay": "foodandcooking:item/clay", "rope": "foodandcooking:item/rope"}


# name: (base colour, spread, flecks of other colours with their share)
COLOURS = {
    "choppedveg": ((196, 122, 48), 14, [((92, 138, 54), 0.3), ((226, 214, 176), 0.2)]),
    "mincedmeat": ((158, 62, 54), 14, [((216, 172, 156), 0.22)]),
    "sausagemix": ((150, 70, 58), 12, [((216, 180, 160), 0.2), ((78, 104, 48), 0.12)]),
    "seasoning-herb": ((88, 116, 58), 16, [((136, 148, 92), 0.2)]),
    "seasoning-wild": ((112, 108, 70), 14, [((150, 104, 144), 0.18)]),
    "intestines": ((204, 142, 132), 10, [((226, 176, 166), 0.2)]),
    "casing": ((222, 204, 184), 8, [((206, 178, 158), 0.15)]),
    "sausage-raw": ((190, 104, 92), 9, [((222, 176, 162), 0.14)]),
    "sausage-cooked": ((126, 64, 38), 9, [((92, 44, 28), 0.18)]),
    "sausage-smoked": ((98, 40, 30), 8, [((66, 28, 22), 0.2)]),
    "dumpling-raw": ((228, 214, 186), 6, [((208, 190, 156), 0.12)]),
    "dumpling-cooked": ((206, 162, 96), 9, [((158, 104, 52), 0.22)]),
    "flatbread-raw": ((224, 208, 172), 6, [((116, 128, 74), 0.06)]),
    "flatbread-cooked": ((198, 150, 86), 10, [((122, 76, 40), 0.16), ((92, 104, 54), 0.05)]),
    "roastroots-raw": ((214, 128, 52), 9, [((98, 122, 58), 0.08)]),
    "roastroots-raw2": ((226, 214, 178), 8, [((98, 122, 58), 0.08)]),
    "roastroots-cooked": ((174, 88, 32), 10, [((92, 52, 26), 0.2)]),
    "roastroots-cooked2": ((196, 158, 96), 10, [((118, 74, 34), 0.2)]),
    "stick-fish": ((222, 170, 150), 8, [((240, 206, 190), 0.2)]),
    "stick-mushroom": ((206, 180, 144), 10, [((168, 132, 94), 0.2)]),
    "stick-fat": ((236, 222, 190), 6, [((214, 192, 150), 0.15)]),
    "sauce-berry": ((122, 30, 62), 10, [((86, 18, 48), 0.2)]),
    "sauce-herb": ((190, 196, 112), 8, [((78, 116, 52), 0.25)]),
    "sauce-onion": ((168, 104, 68), 10, [((212, 176, 140), 0.25)]),
    "sauce-honey": ((222, 152, 40), 7, [((240, 186, 84), 0.15)]),
    "sauce-gravy": ((110, 72, 44), 7, [((74, 48, 32), 0.15)]),
    "sauce-cheese": ((240, 206, 112), 6, [((250, 228, 160), 0.15)]),
    "seasoned-raw": ((168, 70, 60), 10, [((92, 110, 54), 0.14), ((216, 170, 156), 0.1)]),
    "seasoned-cooked": ((120, 74, 44), 10, [((64, 74, 36), 0.14), ((82, 48, 30), 0.14)]),
    "marinated-raw": ((132, 44, 44), 9, [((94, 28, 34), 0.2), ((92, 110, 54), 0.08)]),
    "marinated-cooked": ((104, 52, 30), 10, [((62, 28, 18), 0.24), ((64, 74, 36), 0.08)]),
    "jerky": ((92, 42, 30), 9, [((64, 28, 22), 0.25)]),
    "jerky-fish": ((186, 150, 108), 9, [((150, 112, 74), 0.2)]),
    "smokedmeat": ((116, 46, 34), 9, [((72, 30, 24), 0.24)]),
    "driedfruit": ((112, 46, 48), 14, [((168, 98, 42), 0.25)]),
    "driedmushroom": ((158, 128, 92), 12, [((112, 86, 58), 0.25)]),
    "pemmican": ((108, 60, 42), 10, [((196, 172, 138), 0.16), ((136, 38, 46), 0.12)]),
    "dish-friedegg": ((240, 236, 222), 5, [((214, 170, 110), 0.08)]),
    "dish-friedegg2": ((236, 168, 44), 8, []),
    "dish-omelette": ((230, 190, 92), 9, [((190, 128, 56), 0.14), ((104, 138, 60), 0.08)]),
    "dish-omelette2": ((230, 190, 92), 9, [((190, 128, 56), 0.14)]),
    "dish-pancakes": ((214, 164, 96), 8, [((166, 108, 54), 0.2)]),
    "dish-pancakes2": ((242, 224, 160), 6, []),
    "dish-berrypancakes": ((206, 154, 96), 8, [((166, 108, 54), 0.18)]),
    "dish-berrypancakes2": ((112, 36, 84), 12, [((70, 44, 120), 0.3)]),
    "dish-hash": ((138, 84, 48), 14, [((206, 120, 48), 0.2), ((104, 138, 60), 0.12)]),
    "dish-hash2": ((138, 84, 48), 14, [((206, 120, 48), 0.2)]),
    "dish-patty": ((122, 70, 42), 10, [((88, 48, 30), 0.2)]),
    "dish-patty2": ((58, 34, 24), 6, []),
    "dish-friedmushrooms": ((178, 134, 82), 12, [((120, 82, 48), 0.25)]),
    "dish-friedmushrooms2": ((206, 172, 122), 10, [((140, 98, 58), 0.2)]),
    "dish-friedfish": ((214, 158, 84), 10, [((164, 104, 48), 0.22)]),
    "dish-friedfish2": ((214, 158, 84), 10, [((164, 104, 48), 0.22)]),
    "dish-meatskewer": ((124, 68, 42), 10, [((80, 42, 28), 0.2)]),
    "dish-meatskewer2": ((206, 128, 54), 12, [((112, 140, 62), 0.3)]),
    "dish-fishskewer": ((218, 188, 144), 9, [((166, 116, 70), 0.18)]),
    "dish-fishskewer2": ((206, 128, 54), 12, [((112, 140, 62), 0.3)]),
    "dish-mushroomskewer": ((176, 140, 98), 11, [((112, 80, 50), 0.22)]),
    "dish-mushroomskewer2": ((206, 128, 54), 12, [((112, 140, 62), 0.3)]),
    "dish-fruitskewer": ((186, 66, 52), 12, [((228, 168, 60), 0.2)]),
    "dish-fruitskewer2": ((226, 170, 68), 12, [((186, 110, 40), 0.2)]),
    "dish-roastredmeat": ((116, 62, 38), 10, [((74, 38, 26), 0.22)]),
    "dish-roastredmeat2": ((84, 46, 28), 8, [((168, 104, 58), 0.12)]),
    "dish-roastbushmeat": ((104, 58, 42), 10, [((70, 38, 28), 0.22)]),
    "dish-roastbushmeat2": ((78, 44, 30), 8, [((150, 94, 56), 0.12)]),
    "dish-roastpoultry": ((198, 134, 68), 10, [((148, 88, 40), 0.22)]),
    "dish-roastpoultry2": ((150, 88, 40), 8, [((214, 160, 90), 0.15)]),
    "board": ((196, 158, 108), 5, [((176, 136, 88), 0.25)]),
    "clay": ((168, 104, 74), 6, [((150, 90, 62), 0.15)]),
    "rope": ((178, 154, 108), 8, [((140, 116, 76), 0.3)]),
}


def texture(name, base, spread, flecks):
    rng = random.Random(name)
    image = Image.new("RGBA", (32, 32))
    pixels = image.load()

    def shade(colour):
        d = rng.randint(-spread, spread)
        return tuple(max(0, min(255, c + d)) for c in colour) + (255,)

    for x in range(32):
        for y in range(32):
            pixels[x, y] = shade(base)
    for colour, share in flecks:
        for _ in range(int(share * 1024 / 3)):
            x, y = rng.randrange(32), rng.randrange(32)
            for dx, dy in rng.choice((((0, 0), (1, 0), (0, 1)), ((0, 0), (1, 0), (2, 0)), ((0, 0), (0, 1), (1, 1)))):
                pixels[(x + dx) % 32, (y + dy) % 32] = shade(colour)
    image.save(os.path.join(ASSETS, "textures", "item", name + ".png"))


def write_shape(path, elements, textures):
    with open(os.path.join(ASSETS, "shapes", path + ".json"), "w", newline="\n") as f:
        json.dump({"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}, f, indent="\t")
        f.write("\n")


if __name__ == "__main__":
    for item, build in ITEMS.items():
        write_shape("item/" + item, build(), {"food": "foodandcooking:item/choppedveg", "food2": "foodandcooking:item/choppedveg", "stick": "foodandcooking:item/board"})
    write_shape("block/preptable", prep_table(), BLOCK_TEXTURES)
    write_shape("block/hangingrack", hanging_rack(), BLOCK_TEXTURES)
    write_shape("item/sauce", sauce(), {"food": "foodandcooking:item/sauce-berry", "clay": "foodandcooking:item/clay"})
    for pieces in range(5):
        write_shape(f"item/roastingstick-{pieces}", roasting_stick(pieces),
                    {"stick": "foodandcooking:item/board", **{f"piece{i}": "foodandcooking:item/mincedmeat" for i in range(4)}})
    pan_textures = {"metal": "game:block/metal/ingot/copper", "food": "foodandcooking:item/dish-omelette", "food2": "foodandcooking:item/dish-hash"}
    write_shape("block/fryingpan", frying_pan(), pan_textures)
    write_shape("block/fryingpan-fire", frying_pan(5, 8), pan_textures)
    write_shape("block/fryingpan-filled", frying_pan(5, 8, True), pan_textures)
    spit_textures = {"wood": "foodandcooking:item/board", "rope": "foodandcooking:item/rope", "food": "foodandcooking:item/dish-roastredmeat", "food2": "foodandcooking:item/dish-roastredmeat2"}
    write_shape("block/spit", spit(), spit_textures)
    write_shape("block/spit-fire", spit(14.9, False), spit_textures)
    write_shape("block/spit-filled", spit(14.9, False, True), spit_textures)
    for colour_name, (base_colour, colour_spread, colour_flecks) in COLOURS.items():
        texture(colour_name, base_colour, colour_spread, colour_flecks)

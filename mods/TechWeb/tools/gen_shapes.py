"""Writes the shapes of the devices. Units are 1/16 block; the engine's axle runs along X.

  stabilityengine.json        everything, for the inventory
  stabilityengine-frame.json  the still parts
  stabilityengine-rotor.json  turns with the axle (drawn by the mechanical power renderer)
"""
import json
import os

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets", "techweb", "shapes")
TEXTURES = {
    "wood": "game:block/wood/planks/generic",
    "iron": "game:block/metal/sheet-plain/iron2",
    "brass": "game:block/metal/sheet-plain/brass3",
    "steel": "game:block/metal/sheet-plain/steel1",
    "temporal": "game:item/resource/temporalgear",
    "frost": "game:block/metal/plate/silver",
}


def box(name, a, b, texture, rot=None, glow=0, origin=(8, 8, 8)):
    dx, dy, dz = (round(b[i] - a[i], 3) for i in range(3))
    sizes = {"north": (dx, dy), "south": (dx, dy), "east": (dz, dy), "west": (dz, dy), "up": (dx, dz), "down": (dx, dz)}
    faces = {f: {"texture": "#" + texture, "uv": [0, 0, u, v]} for f, (u, v) in sizes.items()}
    if glow:
        for face in faces.values():
            face["glow"] = glow
    element = {"name": name, "from": list(a), "to": list(b), "faces": faces}
    if rot:
        element["rotationOrigin"] = list(origin)
        element["rotation" + rot[0]] = rot[1]
    return element


def wheel(name, x1, x2, radius, width, texture, glow=0):
    """Two crossed squares around the X axle read as a toothed wheel at this size."""
    half = width / 2
    parts = []
    for i, angle in enumerate((0, 45)):
        shrink = 0.02 * i
        for tag, a, b in (("A", (x1 + shrink, 8 - radius, 8 - half), (x2 - shrink, 8 + radius, 8 + half)),
                          ("B", (x1 + shrink + 0.01, 8 - half, 8 - radius), (x2 - shrink - 0.01, 8 + half, 8 + radius))):
            parts.append(box(f"{name}{angle}{tag}", a, b, texture, ("X", angle) if angle else None, glow))
    return parts


def engine_frame():
    parts = [box("Base", (0, 0, 1), (16, 2, 15), "wood"), box("Top", (2, 14, 3), (14, 15.5, 13), "iron")]
    for x in (2, 12.5):
        for z in (3, 11.5):
            parts.append(box(f"Post{x}{z}", (x, 2, z), (x + 1.5, 14, z + 1.5), "iron"))
        parts.append(box(f"Bearing{x}", (x, 6, 6), (x + 1.5, 10, 10), "brass"))
        parts.append(box(f"Brace{x}", (x + 0.25, 2, 7), (x + 1.25, 6, 9), "iron"))
    parts.append(box("Crown", (6.5, 15.5, 6.5), (9.5, 16, 9.5), "temporal", glow=60))
    return parts


def engine_rotor():
    return ([box("Axle", (0, 7, 7), (16, 9, 9), "wood")]
            + wheel("Left", 4, 5, 4, 3.4, "brass") + wheel("Gear", 7.25, 8.75, 5.5, 4.2, "temporal", glow=60) + wheel("Right", 11, 12, 4, 3.4, "brass"))


def lamp():
    parts = [box("Base", (4.5, 0, 4.5), (11.5, 1.5, 11.5), "iron"), box("Cap", (4.5, 11.5, 4.5), (11.5, 13, 11.5), "iron"),
             box("Knob", (7, 13, 7), (9, 14.5, 9), "brass"),
             box("Core", (6.5, 3, 6.5), (9.5, 10, 9.5), "frost", glow=120), box("Core2", (6.52, 3.4, 6.52), (9.48, 9.6, 9.48), "frost", ("Y", 45), glow=120)]
    for x in (4.75, 10.25):
        for z in (4.75, 10.25):
            parts.append(box(f"Bar{x}{z}", (x, 1.5, z), (x + 1, 11.5, z + 1), "iron"))
    return parts


def worldheart():
    parts = [box("Base", (1, 0, 1), (15, 2, 15), "steel"), box("Step", (3, 2, 3), (13, 3.5, 13), "brass"),
             box("Heart", (5.5, 6.5, 5.5), (10.5, 11.5, 10.5), "temporal", glow=160),
             box("Heart2", (5.52, 6.52, 5.52), (10.48, 11.48, 10.48), "frost", ("Y", 45), glow=160, origin=(8, 9, 8))]
    for i, (x1, z1, x2, z2) in enumerate(((1.5, 1.5, 3, 3), (13, 1.5, 14.5, 3), (1.5, 13, 3, 14.5), (13, 13, 14.5, 14.5))):
        parts.append(box(f"Pillar{i}", (x1, 2, z1), (x2, 14.5, z2), "steel"))
    for i, (a, b) in enumerate((((1.5, 14.5, 1.5), (14.5, 16, 3)), ((1.5, 14.5, 13), (14.5, 16, 14.5)), ((1.5, 14.5, 3), (3, 16, 13)), ((13, 14.5, 3), (14.5, 16, 13)))):
        parts.append(box(f"Ring{i}", a, b, "brass"))
    return parts


def mainspring():
    parts = [box("Arbor", (7.25, 0, 7.25), (8.75, 2.5, 8.75), "brass")]
    for i, r in enumerate((2, 3.25, 4.5)):
        t = 0.5
        parts += [box(f"N{i}", (8 - r, 0.5, 8 - r), (8 + r, 2, 8 - r + t), "steel"), box(f"S{i}", (8 - r, 0.5, 8 + r - t), (8 + r, 2, 8 + r), "steel"),
                  box(f"W{i}", (8 - r, 0.5, 8 - r + t), (8 - r + t, 2, 8 + r - t), "steel"), box(f"E{i}", (8 + r - t, 0.5, 8 - r + t), (8 + r, 2, 8 + r - t), "steel")]
    return parts


def windingkey():
    return [box("Shaft", (7.25, 0.5, 1), (8.75, 2, 10), "steel"), box("Bit", (6.75, 0.25, 0), (9.25, 2.25, 2), "steel"),
            box("BowL", (3, 0.5, 10), (6, 2, 14), "brass"), box("BowR", (10, 0.5, 10), (13, 2, 14), "brass"), box("BowMid", (6, 0.75, 10), (10, 1.75, 12), "brass"),
            box("Gem", (7, 1.75, 10), (9, 2.4, 12), "temporal", glow=60)]


def chronometer():
    parts = [box("Case", (4, 0, 4), (12, 2, 12), "brass"), box("Dial", (4.75, 2, 4.75), (11.25, 2.2, 11.25), "frost"),
             box("Hand", (7.75, 2.2, 5.25), (8.25, 2.4, 8.25), "iron"), box("Hand2", (7.75, 2.2, 7.75), (10.25, 2.4, 8.25), "iron"),
             box("Heart", (7.5, 2.3, 7.5), (8.5, 2.7, 8.5), "temporal", glow=60)]
    parts.append(box("Crown", (7, 0.5, 2.75), (9, 1.5, 4), "brass"))
    return parts


def setting():
    return [box("Mount", (6, 0, 6), (10, 1, 10), "iron"), box("ClawL", (5.5, 0, 7), (6, 2, 9), "iron"), box("ClawR", (10, 0, 7), (10.5, 2, 9), "iron"),
            box("Shard", (6.75, 1, 6.75), (9.25, 3, 9.25), "shard", ("Y", 45), glow=100), box("Tip", (7.35, 3, 7.35), (8.65, 4, 8.65), "shard", ("Y", 45), glow=100)]


def write(path, elements, extra=None):
    used = {face["texture"][1:] for element in elements for face in element["faces"].values()}
    textures = {name: texture for name, texture in {**TEXTURES, **(extra or {})}.items() if name in used}
    shape = {"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}
    with open(os.path.join(OUT, path + ".json"), "w", newline="\n") as f:
        json.dump(shape, f, indent="\t")
        f.write("\n")


write("block/stabilityengine", engine_frame() + engine_rotor())
write("block/stabilityengine-frame", engine_frame())
write("block/stabilityengine-rotor", engine_rotor())
write("block/stillnesslamp", lamp())
write("block/worldheart", worldheart())
write("item/mainspring", mainspring())
write("item/windingkey", windingkey())
write("item/chronometer", chronometer())
write("item/setting", setting(), {"shard": "game:block/metal/plate/silver"})

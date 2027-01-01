"""Writes the fireplace and flue shapes. Run from anywhere: python3 gen_shapes.py"""
import json
import pathlib

OUT = pathlib.Path(__file__).resolve().parent.parent / "assets/harshseasons/shapes/block"
WALL = "game:block/stone/cobblestone/granite1"
SOOT = "game:block/coal/bituminous"


def box(name, frm, to, tex, faces="neswud", glow=0, inner=None, rot=None):
    """A box with each face's texture taken from where it sits in the block, so neighbours line up."""
    (x1, y1, z1), (x2, y2, z2) = frm, to
    uv = {
        "n": [16 - x2, 16 - y2, 16 - x1, 16 - y1], "s": [x1, 16 - y2, x2, 16 - y1],
        "e": [16 - z2, 16 - y2, 16 - z1, 16 - y1], "w": [z1, 16 - y2, z2, 16 - y1],
        "u": [x1, z1, x2, z2], "d": [x1, z1, x2, z2],
    }
    names = dict(n="north", e="east", s="south", w="west", u="up", d="down")
    el = {"name": name, "from": list(frm), "to": list(to), "faces": {}}
    for key, side in names.items():
        texture = (inner or {}).get(key, tex)
        face = {"texture": "#" + texture, "uv": uv[key]}
        if key not in faces:
            face["enabled"] = False
        if glow:
            face["glow"] = glow
        el["faces"][side] = face
    if rot:
        el.update(rot)
    return el


def log(name, frm, to, yaw, pitch=0, end="logend", bark="bark"):
    el = box(name, frm, to, bark, inner={"e": end, "w": end})
    w, h, d = (b - a for a, b in zip(frm, to))
    for side, size in dict(north=(w, h), south=(w, h), up=(w, d), down=(w, d), east=(d, h), west=(d, h)).items():
        el["faces"][side]["uv"] = [2, 2, 2 + size[0], 2 + size[1]]
    el.update({"rotationOrigin": [8, frm[1], 8], "rotationY": yaw, "rotationZ": pitch})
    return el


def fireplace(lit):
    """The opening faces south, which is towards whoever places it."""
    e = [
        box("Hearth", (0, 0, 0), (16, 2, 16), "wall", inner={"u": "soot"}),
        box("Back", (0, 2, 0), (16, 16, 3), "wall", "nsewu", inner={"s": "soot"}),
        box("Left", (0, 2, 3), (3, 16, 16), "wall", "sewu", inner={"e": "soot"}),
        box("Right", (13, 2, 3), (16, 16, 16), "wall", "sewu", inner={"w": "soot"}),
        box("Lintel", (3, 12, 12), (13, 16, 16), "wall", "nsud", inner={"n": "soot", "d": "soot"}),
    ]
    bark, end = ("burnt", "burnt") if lit else ("bark", "logend")
    e += [
        log("LogA", (4, 2, 6), (12, 4, 8), 12, bark=bark, end=end),
        log("LogB", (4, 2, 9), (12, 4, 11), -10, bark=bark, end=end),
        log("LogC", (4, 4, 7), (12, 6, 9), 35, bark=bark, end=end),
    ]
    if lit:  # The flames are particles, set in the block type.
        e.append(box("Embers", (4, 2, 5), (12, 2.6, 12), "ember", "nesu", glow=180))
    return e


def flue():
    return [
        box("N", (0, 0, 0), (16, 16, 4), "wall", inner={"s": "soot"}),
        box("S", (0, 0, 12), (16, 16, 16), "wall", inner={"n": "soot"}),
        box("W", (0, 0, 4), (4, 16, 12), "wall", "ewud", inner={"e": "soot"}),
        box("E", (12, 0, 4), (16, 16, 12), "wall", "ewud", inner={"w": "soot"}),
    ]


def write(name, elements, extra=None):
    textures = {"wall": WALL, "soot": SOOT, **(extra or {})}
    shape = {"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}
    (OUT / f"{name}.json").write_text(json.dumps(shape, indent=1) + "\n")


wood = {"bark": "game:block/wood/firepit/log", "logend": "game:block/wood/debarked/birch"}
write("fireplace-unlit", fireplace(False), wood)
write("fireplace-lit", fireplace(True), {"burnt": "game:block/wood/firepit/burntlog", "ember": "game:block/coal/ember"})
write("flue", flue())

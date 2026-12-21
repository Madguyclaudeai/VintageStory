#!/usr/bin/env python3
"""Generates the simple box shapes for River Currents blocks (sluice gate, flume).

Run from the mod folder: python3 tools/gen_shapes.py
Shapes face "we" (gate panel / flume channel along the x axis); block JSON rotates them for "ns".
"""
import json
import os

OUT = os.path.join(os.path.dirname(__file__), "..", "assets", "rivercurrents", "shapes", "block")
WOOD = "game:block/wood/planks/generic"


def box(name, frm, to):
    faces = {}
    sizes = {
        "north": (to[0] - frm[0], to[1] - frm[1]),
        "south": (to[0] - frm[0], to[1] - frm[1]),
        "east": (to[2] - frm[2], to[1] - frm[1]),
        "west": (to[2] - frm[2], to[1] - frm[1]),
        "up": (to[0] - frm[0], to[2] - frm[2]),
        "down": (to[0] - frm[0], to[2] - frm[2]),
    }
    for face, (w, h) in sizes.items():
        faces[face] = {"texture": "#wood", "uv": [0, 0, max(w, 0.5), max(h, 0.5)]}
    return {"name": name, "from": frm, "to": to, "faces": faces}


def shape(elements):
    return {"textureWidth": 16, "textureHeight": 16, "textures": {"wood": WOOD}, "elements": elements}


posts = [box("postW", [0, 0, 5], [2, 16, 11]), box("postE", [14, 0, 5], [16, 16, 11])]
gates = {
    "sluicegate-closed": posts + [box("panel", [2, 0, 7], [14, 16, 9])],
    # Raised: the panel sits in the top of the frame, water passes underneath.
    "sluicegate-open": posts + [box("panel", [2, 13, 7], [14, 16, 9])],
    "flume": [
        box("floor", [0, 0, 0], [16, 2, 16]),
        box("wallN", [0, 2, 0], [16, 16, 2]),
        box("wallS", [0, 2, 14], [16, 16, 16]),
    ],
}

os.makedirs(OUT, exist_ok=True)
for name, elements in gates.items():
    with open(os.path.join(OUT, name + ".json"), "w") as f:
        json.dump(shape(elements), f, indent="\t")
        f.write("\n")
    print("wrote", name)

#!/usr/bin/env python3
"""Writes the block shapes in assets/roomsandcellars/shapes/block. Sizes are in sixteenths of a block."""
import json
import os

OUT = os.path.join(os.path.dirname(__file__), "../assets/roomsandcellars/shapes/block")


def box(name, start, end, texture):
    size = [b - a for a, b in zip(start, end)]
    across = {"north": (0, 1), "south": (0, 1), "east": (2, 1), "west": (2, 1), "up": (0, 2), "down": (0, 2)}
    faces = {}
    for face, (u, v) in across.items():
        faces[face] = {"texture": "#" + texture, "uv": [0, 0, min(16, size[u]), min(16, size[v])]}
    return {"name": name, "from": start, "to": end, "faces": faces}


def write(name, elements):
    shape = {"editor": {}, "textureWidth": 16, "textureHeight": 16, "textures": {}, "elements": elements}
    with open(os.path.join(OUT, name + ".json"), "w") as file:
        json.dump(shape, file, indent=1)
        file.write("\n")


def vent_pipe():
    elements = [box("body", [0, 0, 0], [16, 16, 16], "brick")]
    # A dark opening on each side, a hair in front of the brick so it doesn't flicker.
    out = 0.05
    for axis in range(3):
        start, end = [4, 4, 4], [12, 12, 12]
        start[axis], end[axis] = -out, 16 + out
        elements.append(box("opening%d" % axis, start, end, "hole"))
    return elements


def ice_pit(full):
    elements = [
        box("floor", [0, 0, 0], [16, 2, 16], "stone"),
        box("north", [0, 2, 0], [16, 14, 2], "stone"),
        box("south", [0, 2, 14], [16, 14, 16], "stone"),
        box("west", [0, 2, 2], [2, 14, 14], "stone"),
        box("east", [14, 2, 2], [16, 14, 14], "stone"),
        box("straw", [2, 2, 2], [14, 4, 14], "straw"),
    ]
    if full:
        elements += [
            box("ice1", [2, 4, 2], [8, 12, 9], "ice"),
            box("ice2", [8, 4, 2], [14, 11, 8], "ice"),
            box("ice3", [2, 4, 9], [9, 11, 14], "ice"),
            box("ice4", [9, 4, 8], [14, 12.5, 14], "ice"),
        ]
    return elements


def straw_ceiling():
    return [
        box("straw", [0, 14, 0], [16, 16, 16], "straw"),
        box("pole1", [0, 13, 3], [16, 14, 4], "wood"),
        box("pole2", [0, 13, 12], [16, 14, 13], "wood"),
    ]


def water_jars():
    elements = [
        box("shelf", [0, 0, 4], [16, 2, 15], "wood"),
        box("rail", [0, 7, 14], [16, 9, 15], "wood"),
    ]
    for index, left in enumerate((0.5, 5.75, 11)):
        right = left + 4.5
        elements += [
            box("jar%d" % index, [left, 2, 7], [right, 9, 11.5], "clay"),
            box("neck%d" % index, [left + 1, 9, 8], [right - 1, 12, 10.5], "clay"),
            box("water%d" % index, [left + 1.5, 12, 8.5], [right - 1.5, 12.1, 10], "water"),
        ]
    return elements


def curtain():
    # Strips that overlap a little, so it reads as something you can push through.
    return [box("strip%d" % i, [i * 4, 0, 7.5 + (i % 2) * 0.6], [i * 4 + 4, 16, 8 + (i % 2) * 0.6], "hide") for i in range(4)]


write("ventpipe", vent_pipe())
write("icepit-empty", ice_pit(False))
write("icepit-full", ice_pit(True))
write("strawceiling", straw_ceiling())
write("waterjars", water_jars())
write("curtain", curtain())

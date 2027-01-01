"""Rough picture of the shapes for checking them outside the game: preview.py out.png shape.json..."""
import json
import sys

import numpy as np
from PIL import Image, ImageDraw

N = 420
QUADS = {"north": (0, 2, 3, 1), "south": (4, 5, 7, 6), "west": (0, 4, 6, 2), "east": (1, 3, 7, 5), "up": (2, 6, 7, 3), "down": (0, 1, 5, 4)}
LIGHT = {"north": .7, "south": .8, "west": .6, "east": .9, "up": 1, "down": .4}


def view(shape, yaw):
    a, p = np.radians(yaw), np.radians(25)
    ry = np.array([[np.cos(a), 0, np.sin(a)], [0, 1, 0], [-np.sin(a), 0, np.cos(a)]])
    rx = np.array([[1, 0, 0], [0, np.cos(p), -np.sin(p)], [0, np.sin(p), np.cos(p)]])
    zbuf, img = np.full((N, N), -1e9), np.full((N, N, 3), 235, np.uint8)
    for e in shape["elements"]:
        f, t = np.array(e["from"], float), np.array(e["to"], float)
        c = np.array([[(f, t)[i][0], (f, t)[j][1], (f, t)[k][2]] for k in (0, 1) for j in (0, 1) for i in (0, 1)])
        if "rotationX" in e:
            r, o = np.radians(e["rotationX"]), np.array(e["rotationOrigin"], float)
            c = (c - o) @ np.array([[1, 0, 0], [0, np.cos(r), -np.sin(r)], [0, np.sin(r), np.cos(r)]]).T + o
        s = (c - 8) @ (rx @ ry).T
        xy = np.stack([N / 2 + s[:, 0] * 17, N / 2 - s[:, 1] * 17], 1)
        for face, q in QUADS.items():
            base = (225, 215, 195) if "thread" in e["faces"][face]["texture"] else (150, 108, 70)
            mask = Image.new("1", (N, N))
            ImageDraw.Draw(mask).polygon([tuple(xy[i]) for i in q], fill=1)
            ys, xs = np.nonzero(np.array(mask))
            m = np.column_stack([xy[list(q)], np.ones(4)])
            if abs(np.linalg.det(m[:3])) < 1e-6 or not len(xs):
                continue
            k = np.linalg.solve(m[:3], s[list(q[:3]), 2])
            z = k[0] * xs + k[1] * ys + k[2]
            keep = z > zbuf[ys, xs]
            zbuf[ys[keep], xs[keep]] = z[keep]
            img[ys[keep], xs[keep]] = [int(v * LIGHT[face]) for v in base]
    return img


rows = [np.hstack([view(json.load(open(p)), yaw) for yaw in (30, 90, 160)]) for p in sys.argv[2:]]
Image.fromarray(np.vstack(rows)).save(sys.argv[1])

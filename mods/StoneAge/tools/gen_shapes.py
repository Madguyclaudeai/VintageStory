"""Writes every shape of the Stone age expansion and the shelter layouts in config/shelters.

Run from anywhere: python3 gen_shapes.py
Shelter units: blocks, x across, y up, z away from the entrance; (0,0,0) is the cell just inside the front, whose
middle is the origin. Shape units: 1/16 block.
"""
import json, math, os

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "assets", "stoneage")
FACES = ("north", "east", "south", "west", "up", "down")


def save(path, data):
    full = os.path.join(ROOT, path)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "w") as f:
        f.write(json.dumps(data, separators=(",", ":")) + "\n")


def r(v):
    return round(v, 3)


def box(name, a, b, tex, origin=None, rot=(0, 0, 0), children=None, extra=None):
    """An element from a to b. Every side must be at most 16 long, or its texture runs into its neighbour in the atlas."""
    sx, sy, sz = (b[i] - a[i] for i in range(3))
    size = {"north": (sx, sy), "south": (sx, sy), "east": (sz, sy), "west": (sz, sy), "up": (sx, sz), "down": (sx, sz)}
    e = {"name": name, "from": [r(v) for v in a], "to": [r(v) for v in b],
         "faces": {f: {"texture": "#" + tex, "uv": [0, 0, r(min(16, size[f][0])), r(min(16, size[f][1]))]} for f in FACES} if tex else {}}
    if any(rot):
        e["rotationOrigin"] = [r(v) for v in (origin or a)]
        for axis, v in zip("XYZ", rot):
            if v:
                e["rotation" + axis] = r(v)
    if children:
        e["children"] = children
    if extra:
        e.update(extra)
    return e


def group(name, at, rot, children, extra=None):
    return box(name, at, at, None, at, rot, children, extra)


def split(a, b, step=16.0):
    n = max(1, math.ceil((b - a) / step - 1e-6))
    return [(a + (b - a) * i / n, a + (b - a) * (i + 1) / n) for i in range(n)]


def beam(name, length, thick, tex, at, rot):
    """A pole standing at `at`, growing up by `length`, then rotated."""
    return group(name, at, rot, [box(f"{name}{i}", (-thick / 2, y0, -thick / 2), (thick / 2, y1, thick / 2), tex)
                                 for i, (y0, y1) in enumerate(split(0, length))])


def shape(textures, elements):
    return {"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}


# --- Shelters -------------------------------------------------------------------------------------------------------

WALL = 0.2


def quarters(cy):
    return [(cy + q / 4, cy + (q + 1) / 4) for q in range(4)]


def clip(cell, x1, x2, y1, y2, z1, z2, out):
    """Adds the part of a box (shelter units) inside this cell, in the cell's own 0..1 units."""
    cx, cy, cz = cell
    lo = [max(0, x1 - cx + .5), max(0, y1 - cy), max(0, z1 - cz + .5)]
    hi = [min(1, x2 - cx + .5), min(1, y2 - cy), min(1, z2 - cz + .5)]
    if all(h - l > 0.01 for l, h in zip(lo, hi)):
        out.append([r(v) for v in lo + hi])


def layout(name, controller, rows, boxes_for, enclosed, vents, support=None):
    """rows[y][z] is a string across x. # wall, E doorway, . free inside, space unused. support: a cell that must be solid."""
    cells = []
    for y, level in enumerate(rows):
        for z, row in enumerate(level):
            for i, c in enumerate(row):
                if c == " ":
                    continue
                cell = (i - len(row) // 2, y, z)
                cells.append({"x": cell[0], "y": y, "z": z, "type": {"#": "wall", "E": "door", ".": "inside"}[c],
                              "boxes": boxes_for(cell) if c == "#" else []})
    data = {"controller": controller, "enclosed": enclosed, "ventsSmoke": vents, "cells": cells}
    if support:
        data["support"] = support
    save(f"config/shelters/{name}.json", data)


def hidetent():
    H, W, L = 3.0, 1.5, 4  # ridge height, half width, length
    half = lambda y: W * (1 - y / H)

    def boxes(cell):
        out = []
        for y1, y2 in quarters(cell[1]):
            h = half((y1 + y2) / 2)
            for x1, x2 in ((h - WALL, h), (-h, WALL - h)):
                clip(cell, x1, x2, y1, y2, -.5, L - .5, out)
            clip(cell, -h, h, y1, y2, L - .7, L - .5, out)
            if y1 >= 2:
                clip(cell, -h, h, y1, y2, -.5, -.3, out)
            else:
                clip(cell, -h, -.45, y1, y2, -.5, -.3, out)
                clip(cell, .45, h, y1, y2, -.5, -.3, out)
        return out

    side = ["#.#"] * 2
    level = ["#E#"] + side + ["###"]
    layout("hidetent", [0, 2, 1], [level, level, [" # "] * 4], boxes, True, False)

    # Drawn from the controller cell (0,2,1): the front bottom middle is at (8,-32,-16) + 8 in z.
    cx, by, fz = 8, -32, -16
    slope, angle = math.hypot(24, 48), math.degrees(math.atan2(24, 48))
    el = []
    for s, sign in (("r", 1), ("l", -1)):
        tiles = [box(f"{s}{i}{j}", (-.5, y0, z0), (.5, y1, z1), "hide" if (i + j) % 3 else "hide2")
                 for i, (y0, y1) in enumerate(split(0, slope)) for j, (z0, z1) in enumerate(split(0, 64))]
        el.append(group("side" + s, (cx + sign * 24, by, fz), (0, 0, sign * angle), tiles))
    for end, z in (("front", fz + 1), ("back", fz + 62)):
        for i in range(12):
            y0, y1 = i * 4, i * 4 + 4
            h = 24 * (1 - (y0 + 2) / 48)
            spans = [(-h, h)] if end == "back" or y0 >= 32 else [(-h, -7), (7, h)]
            for k, (x0, x1) in enumerate(spans):
                if x1 - x0 < .5:
                    continue
                for j, (a, b) in enumerate(split(x0, x1)):
                    el.append(box(f"{end}{i}{k}{j}", (cx + a, by + y0, z), (cx + b, by + y1, z + 1), "hide"))
        for sign in (1, -1):
            el.append(beam(f"pole{end}{sign}", slope + 7, 1.6, "pole", (cx + sign * 24, by, z + .5), (0, 0, sign * angle)))
    for k, sign in enumerate((1, -1)):  # the door flaps, tied open
        el.append(group(f"flap{k}", (cx + sign * 7, by, fz + .5), (0, sign * 70, 0),
                        [box(f"flap{k}{j}", (min(0, -sign * 7), y0, -.3), (max(0, -sign * 7), y1, .3), "hide2") for j, (y0, y1) in enumerate(split(1, 30))]))
    el.append(group("ridge", (cx, by + 47.5, fz - 3), (90, 0, 0),
                    [box(f"ridge{i}", (-.8, a, -.8), (.8, b, .8), "pole") for i, (a, b) in enumerate(split(0, 70))]))
    save("shapes/block/shelter/hidetent.json", shape(TENT_TEX, el))


def tipi():
    H, W = 5.0, 2.5
    half = lambda y: W * (1 - y / H)

    def boxes(cell):
        out = []
        for y1, y2 in quarters(cell[1]):
            h = half((y1 + y2) / 2)
            clip(cell, h - WALL, h, y1, y2, 2 - h, 2 + h, out)
            clip(cell, -h, WALL - h, y1, y2, 2 - h, 2 + h, out)
            clip(cell, -h, h, y1, y2, 2 + h - WALL, 2 + h, out)
            if y1 >= 2:
                clip(cell, -h, h, y1, y2, 2 - h, 2 - h + WALL, out)
            else:
                clip(cell, -h, -.5, y1, y2, 2 - h, 2 - h + WALL, out)
                clip(cell, .5, h, y1, y2, 2 - h, 2 - h + WALL, out)
        return out

    inside = "#...#"
    level = ["##E##", inside, inside, inside, "#####"]
    layout("tipi", [0, 3, 2], [level, level, ["     ", " ### ", " #.# ", " ### ", "     "], ["     ", "     ", "  #  "]], boxes, True, True)

    cx, by, cz = 8, -48, 8
    slope, angle = math.hypot(40, 80), math.degrees(math.atan2(40, 80))
    el = []
    n = 12
    for s in range(4):
        strips = []
        for i in range(n):  # stops short of the tip: the gap is the smoke hole
            y0, y1 = slope * .88 * i / n, slope * .88 * (i + 1) / n
            h = 40 * (1 - (y0 + y1) / 2 / slope)
            door = s == 0 and y0 * math.cos(math.radians(angle)) < 31
            for k, (x0, x1) in enumerate([(-h, -8), (8, h)] if door else [(-h, h)]):
                for j, (a, b) in enumerate(split(x0, x1)):
                    strips.append(box(f"s{s}{i}{k}{j}", (a, y0, 0), (b, y1, .8), "hide" if (i + j + k) % 4 else "hide2"))
        # Side 0 is the front (north). Leaning inwards from the north edge means the top moves to +z.
        el.append(group(f"turn{s}", (cx, by, cz), (0, 90 * s, 0), [group(f"lean{s}", (0, 0, -40), (angle, 0, 0), strips)]))
    for k in range(8):  # poles run up the corners and sides and stick out of the top
        a = math.radians(45 * k)
        reach = 40 * (math.sqrt(2) if k % 2 else 1) - 1.5
        lean = math.degrees(math.atan2(reach, 80))
        el.append(group(f"poleturn{k}", (cx, by, cz), (0, 45 * k, 0),
                        [beam(f"tipole{k}", math.hypot(reach, 80) + 14, 1.8, "pole", (0, 0, -reach), (lean, 0, 0))] if k else
                        [beam("tipole0", 50, 1.8, "pole", (0, 34, -reach * (1 - 34 / 80)), (lean, 0, 0))]))
    save("shapes/block/shelter/tipi.json", shape(TENT_TEX, el))


def leanto():
    H, D = 2.6, 3.0  # height at the front edge, depth
    top = lambda z: H * (1 - (z + .5) / D)

    def boxes(cell):
        out = []
        for q in range(4):
            z1 = cell[2] - .5 + q / 4
            y = top(z1 + .125)
            clip(cell, -1.5, 1.5, y - .22, y + .22, z1, z1 + .25, out)
        return out

    layout("leanto", [0, 2, 0], [["...", "...", "###"], ["...", "###", "   "], ["###"]], boxes, False, True)

    cx, by, fz = 8, -32, 0
    h, d = H * 16, D * 16
    slope, angle = math.hypot(h, d), math.degrees(math.atan2(d, h))
    tiles = [box(f"t{i}{j}", (x0, y0, (i + j) % 2 * .6 - 1), (x1, y1, (i + j) % 2 * .6 + 1), "brush" if (i + j) % 2 else "brush2")
             for i, (y0, y1) in enumerate(split(-1, slope + 2, 9)) for j, (x0, x1) in enumerate(split(-25, 25, 10))]
    ribs = [box(f"rib{j}{i}", (x - .7, a, -2.4), (x + .7, b, -1), "pole") for j, x in enumerate((-21, -7, 7, 21)) for i, (a, b) in enumerate(split(0, slope + 3))]
    el = [group("roof", (cx, by, fz + d), (-angle, 0, 0), tiles + ribs)]
    for k, x in enumerate((-22, 22)):
        el.append(beam(f"post{k}", h + 3, 2, "pole", (cx + x, by, fz + 1.5), (0, 0, 0)))
    el.append(group("lintel", (cx - 25, by + h - 2, fz + 1.5), (0, 0, -90), [box(f"l{i}", (-.9, a, -.9), (.9, b, .9), "pole") for i, (a, b) in enumerate(split(0, 50))]))
    save("shapes/block/shelter/leanto.json", shape(
        {"brush": "game:block/hay/normal-side", "brush2": "game:block/hay/aged-side", "pole": "game:block/wood/debarked/oak"}, el))


def brush():
    """Brush laid on a ridge pole that rests on a tree or rock behind it. Open at the front."""
    H, W, L = 3.0, 1.5, 2
    half = lambda y: W * (1 - y / H)

    def boxes(cell):
        out = []
        for y1, y2 in quarters(cell[1]):
            h = half((y1 + y2) / 2)
            for x1, x2 in ((h - .25, h), (-h, .25 - h)):
                clip(cell, x1, x2, y1, y2, -.5, L - .5, out)
        return out

    layout("brush", [0, 2, 1], [["#.#"] * L, ["#.#"] * L, [" # "] * L], boxes, False, True, [0, 2, L])

    cx, by, fz = 8, -32, -16
    slope, angle = math.hypot(24, 48), math.degrees(math.atan2(24, 48))
    el = []
    for s, sign in (("r", 1), ("l", -1)):
        kids = []
        for i, (y0, y1) in enumerate(split(-1, slope, 7)):
            for j, (z0, z1) in enumerate(split(0, 32, 8)):
                bump = (i * 5 + j * 3) % 4 * .5
                a, b = sorted((sign * -1, sign * (1 + bump)))
                kids.append(box(f"{s}{i}{j}", (a, y0, z0), (b, y1 + 1.2, z1), "brush" if (i + 2 * j) % 3 else "brush2"))
        for j, z in enumerate((2, 12, 21, 30)):  # branches under the brush, sticking out at the top
            a, b = sorted((sign * -2.4, sign * -1))
            kids += [box(f"rib{s}{j}{i}", (a, y0, z - .7), (b, y1, z + .7), "pole") for i, (y0, y1) in enumerate(split(0, slope + 3 + j % 2 * 2))]
        for j, (y, z, tilt) in enumerate(((10, 6, 24), (26, 19, -18), (40, 10, 30))):  # twigs holding it down
            a = sign * 3
            kids.append(box(f"twig{s}{j}", (a - .4, y - 6, z - .4), (a + .4, y + 6, z + .4), "pole", (a, y, z), (tilt, 0, 0)))
        el.append(group("side" + s, (cx + sign * 24, by, fz), (0, 0, sign * angle), kids))
    el.append(group("ridge", (cx, by + 46.5, fz - 4), (90, 0, 0),
                    [box(f"ridge{i}", (-1, a, -1), (1, b, 1), "pole") for i, (a, b) in enumerate(split(0, 36))]))
    save("shapes/block/shelter/brush.json", shape(BRUSH_TEX, el))


def yurt():
    """Eight straight walls two blocks high and a low cone on top. Inner width 5, the crown stays open for smoke."""
    A, WALL_H, T = 3.5, 2.0, .3
    radius = lambda y: A - max(0, y - WALL_H) * 1.5

    def ring(cell, y1, y2, reach, thick, out):
        for q in range(4):  # quarter-block strips across z, following the eight sides
            z1 = cell[2] - 3 - .5 + q / 4
            far = max(abs(z1), abs(z1 + .25))
            if far > reach + .01:
                continue
            w = min(reach, reach * math.sqrt(2) - far + .25)
            z = cell[2] - .5 + q / 4
            if far > reach - thick + .01:
                clip(cell, -w, w, y1, y2, z, z + .25, out)
            else:
                clip(cell, w - thick, w, y1, y2, z, z + .25, out)
                clip(cell, -w, thick - w, y1, y2, z, z + .25, out)

    def boxes(cell):
        out = []
        if cell[1] < 2:
            ring(cell, cell[1], cell[1] + 1, A, T, out)
        elif cell[1] == 4:
            clip(cell, -.5, .5, 4, 4.25, 2.5, 3.5, out)
        else:
            for y1, y2 in quarters(cell[1]):
                ring(cell, y1, y2, radius(y1), 1 if y2 == 3 else .5, out)
        return out

    wall = [" ##E## "] + ["#.....#"] * 5 + [" ##### "]
    eave = [" ##### ", "#######", "##...##", "##...##", "##...##", "#######", " ##### "]
    top = ["       "] * 2 + ["  ###  ", "  #.#  ", "  ###  "]
    layout("yurt", [0, 4, 3], [wall, wall, eave, top, ["       "] * 3 + ["   #   "]], boxes, True, True)

    cx, by, cz = 8, -64, 8
    tan = math.tan(math.radians(22.5))
    el = []
    for s in range(8):
        w, kids = 56 * tan, []
        spans = [(-w, -8), (8, w)] if s == 0 else [(-w, w)]
        for i, (y0, y1) in enumerate(split(0, 32)):
            for k, (x0, x1) in enumerate(spans):
                for j, (a, b) in enumerate(split(x0, x1)):
                    kids.append(box(f"w{s}{i}{k}{j}", (a, y0, -56), (b, y1, -55), "hide" if (s + i + j) % 3 else "hide2"))
        for i, y in enumerate((9, 22)):  # ropes round the outside
            for k, (x0, x1) in enumerate(spans):
                for j, (a, b) in enumerate(split(x0, x1)):
                    kids.append(box(f"band{s}{i}{k}{j}", (a, y, -56.5), (b, y + 1, -56), "rope"))
        if s == 0:
            for k, x in enumerate((-9, 7.4)):
                kids += [box(f"jamb{k}{i}", (x, a, -56.8), (x + 1.6, b, -54.6), "pole") for i, (a, b) in enumerate(split(0, 32))]
            kids += [box(f"lintel{j}", (a, 31.2, -56.8), (b, 32.8, -54.6), "pole") for j, (a, b) in enumerate(split(-10, 10))]
            kids.append(group("flap", (-8, 0, -56.6), (0, 0, 0), [box(f"flap{i}{j}", (a, y0, -.8), (b, y1, 0), "hide2")
                              for i, (y0, y1) in enumerate(split(1, 31)) for j, (a, b) in enumerate(split(-13, 0))]))
        el.append(group(f"wall{s}", (cx, by, cz), (0, 45 * s, 0), kids))

        lean, slope = math.degrees(math.atan2(48, 32)), math.hypot(48, 32)
        strips, n = [], 15
        for i in range(n):  # starts below the edge so that rain runs clear of the wall
            y0, y1 = -3 + (slope + 3) * i / n, -3 + (slope + 3) * (i + 1) / n
            h = (56 - y0 * 48 / slope) * tan
            strips += [box(f"r{s}{i}{j}", (a, y0, -.2 + i % 2 * .1), (b, y1 + .3, .8 + i % 2 * .1), "hide" if (s * 2 + i // 3 + j) % 4 else "hide2")
                       for j, (a, b) in enumerate(split(-h, h))]
        el.append(group(f"roof{s}", (cx, by, cz), (0, 45 * s, 0), [group(f"pitch{s}", (0, 32, -56), (lean, 0, 0), strips)]))

        corner, reach = 55 / math.cos(math.radians(22.5)), 48 / math.cos(math.radians(22.5))
        el.append(group(f"post{s}", (cx, by, cz), (0, 45 * s + 22.5, 0), [
            beam(f"upright{s}", 32, 1.6, "pole", (0, 0, -corner + 1), (0, 0, 0)),
            beam(f"rafter{s}", math.hypot(reach, 32) + 2, 1.4, "pole", (0, 31, -corner + 1), (math.degrees(math.atan2(reach, 32)), 0, 0))]))
        el.append(group(f"crown{s}", (cx, by, cz), (0, 45 * s, 0), [box(f"crownpole{s}", (-3.9, 63, -9), (3.9, 65, -7.4), "pole")]))
    el += [box("crossx", (0, 0, 7.4), (16, 1, 8.6), "pole"), box("crossz", (7.4, 0, 0), (8.6, 1, 16), "pole")]
    save("shapes/block/shelter/yurt.json", shape(TENT_TEX, el))


BRUSH_TEX = {"brush": "game:block/hay/normal-side", "brush2": "game:block/hay/aged-side", "pole": "game:block/wood/debarked/oak", "rope": "game:block/cloth/reedrope"}
TENT_TEX = {"hide": "game:item/resource/hide/scraped", "hide2": "game:block/cloth/rawhide", "pole": "game:block/wood/debarked/oak", "rope": "game:block/cloth/reedrope"}


def bundles():
    def bundle(tex, inner):
        el = [group("roll", (0, 4, 8), (0, 0, 0), [box("core", (1, -3, -3), (15, 3, 3), tex), box("core2", (1, -3, -3), (15, 3, 3), tex, (8, 0, 0), (45, 0, 0))])]
        for i, x in enumerate((3.5, 11.5)):
            el.append(box(f"tie{i}", (x, .6, 4.6), (x + 1, 7.4, 11.4), "rope"))
        if inner:
            el += [box("p1", (0, 6.6, 7), (16, 8, 8.4), "pole"), box("p2", (0, 6.2, 9), (16, 7.6, 10.4), "pole")]
        return el
    save("shapes/block/shelter/hidetent-bundle.json", shape(TENT_TEX, bundle("hide", True)))
    save("shapes/block/shelter/tipi-bundle.json", shape(TENT_TEX, bundle("hide2", True) + [box("p3", (0, 7.6, 7.6), (16, 9, 9), "pole")]))
    save("shapes/block/shelter/leanto-bundle.json", shape(
        {"brush": "game:block/hay/normal-side", "pole": "game:block/wood/debarked/oak", "rope": "game:block/cloth/reedrope"}, bundle("brush", True)))
    save("shapes/block/shelter/yurt-bundle.json", shape(TENT_TEX, bundle("hide", True) + [
        box("second", (2, 0, 10.5), (14, 5.5, 16), "hide2"), box("p3", (0, 7.6, 7.6), (16, 9, 9), "pole"), box("tie3", (4, -.3, 10.2), (5, 5.9, 16.3), "rope"), box("tie4", (11, -.3, 10.2), (12, 5.9, 16.3), "rope")]))
    save("shapes/block/shelter/brush-bundle.json", shape(BRUSH_TEX, [
        box("a", (1, 0, 5), (15, 1.4, 6.4), "pole"), box("b", (0, 0, 7.4), (16, 1.6, 9), "pole"), box("c", (2, 0, 10), (14, 1.4, 11.4), "pole"),
        box("d", (3, 1.4, 4.5), (13, 3.6, 12), "brush", (8, 2, 8), (0, 12, 0)), box("e", (4, 3.4, 5.5), (12, 5, 11), "brush2", (8, 4, 8), (0, -16, 0))]))
    save("shapes/block/bedroll/inventory.json", shape(BED_TEX, bundle("fur", False)))


# --- Bedroll: lies along x, the head end at -x, like vanilla beds before rotation -----------------------------------------

BED_TEX = {"fur": "game:block/cloth/pelt", "hide": "game:item/resource/hide/scraped", "rope": "game:block/cloth/reedrope"}


def bedroll():
    save("shapes/block/bedroll/head.json", shape(BED_TEX, [
        box("mat", (1, 0, 1.5), (16, 1.2, 14.5), "hide"), box("fur", (5, 1.2, 1), (16, 2.6, 15), "fur"),
        box("fold", (4, 1.2, 1), (6.5, 3.2, 15), "hide"), box("pillow", (1.2, 1.2, 3), (4, 3.2, 13), "fur")]))
    save("shapes/block/bedroll/feet.json", shape(BED_TEX, [
        box("mat", (0, 0, 1.5), (14, 1.2, 14.5), "hide"), box("fur", (0, 1.2, 1), (14.5, 2.6, 15), "fur")]))


# --- Drying rack: the rail runs along x, four things hang from it -----------------------------------------------------------

def dryingrack():
    el = []
    for k, x in enumerate((1, 15)):
        for j, sign in enumerate((1, -1)):
            el.append(beam(f"leg{k}{j}", 15.6, 1.2, "pole", (x, 0, 8 + sign * 4.5), (-sign * 17, 0, 0)))
        el.append(box(f"tie{k}", (x - .9, 13, 7.1), (x + .9, 14.6, 8.9), "rope"))
    for k, y in enumerate((13.4,)):
        el.append(box(f"rail{k}", (0, y, 7.4), (16, y + 1.2, 8.6), "pole"))
    for k, sign in enumerate((1, -1)):
        el.append(box(f"low{k}", (0, 5, 8 + sign * 3 - .5), (16, 6, 8 + sign * 3 + .5), "pole"))
    save("shapes/block/dryingrack.json", shape({"pole": "game:block/wood/debarked/oak", "rope": "game:block/cloth/reedrope"}, el))


# --- Canoes: lie along x like the raft, the bow at -x --------------------------------------------------------------------

def point(code, x, y, z, ry=0):
    return {"code": code, "posX": str(float(x)), "posY": str(float(y)), "posZ": str(float(z)), "rotationX": "0.0", "rotationY": str(float(ry)), "rotationZ": "0.0"}


def canoe(name, textures, wall, ribs):
    """The hull in 8-long slices: a flat bottom, and sides that lean out and close towards both ends."""
    kids, L, n = [], 88, 11
    for i in range(n):
        x0, x1 = -L / 2 + L * i / n, -L / 2 + L * (i + 1) / n
        t = abs((x0 + x1) / 2) / (L / 2)
        h = 9.5 * math.sqrt(max(.05, 1 - t ** 2.6)) * .85 + .8  # half width at the bottom
        lift = 5 * t ** 4
        kids.append(box(f"floor{i}", (x0, lift, -h + 1), (x1, lift + 2.4, h - 1), "in"))
        for s, sign in (("l", 1), ("r", -1)):
            a, b = sorted((sign * (h - 1), sign * (h - 1 + wall)))
            kids.append(box(f"side{s}{i}", (x0, lift, a), (x1, lift + 8, b), "out", (x0, lift, sign * (h - 1)), (sign * 12, 0, 0)))
            top = h - 1 + 8 * math.sin(math.radians(12))
            a, b = sorted((sign * top, sign * (top + 1.2)))
            kids.append(box(f"rim{s}{i}", (x0, lift + 7.4, a), (x1, lift + 8.6, b), "rim"))
        if ribs and 1 < i < n - 2:
            kids.append(box(f"rib{i}", ((x0 + x1) / 2 - .5, lift + 2.4, -h + 1.5), ((x0 + x1) / 2 + .5, lift + 2.9, h - 1.5), "rim"))
    for s, x in (("bow", -L / 2 - 1), ("stern", L / 2 - 1)):
        kids.append(box(s, (x, 3.5, -1.8), (x + 2, 14.5, 1.8), "rim"))
    for k, x in enumerate((-14, 14)):
        kids.append(box(f"thwart{k}", (x - 1, 5.6, -8.5), (x + 1, 6.6, 8.5), "rim"))
    empty = lambda code, x, y, z, ry: box(code[:-2], (x - 8, y, z - 8), (x + 8, y + 7, z + 8), None, None, (0, 0, 0), None,
                                          {"attachmentpoints": [point(code, 8, 0, 8, ry)]})
    kids += [empty("FrontSeatAP", -20, 2.4, 0, 0), empty("BackSeatAP", 20, 2.4, 0, 180)]
    kids.append(box("OarStorage", (-22, 8.6, 6), (22, 10, 8), None, None, (0, 0, 0), None, {"attachmentpoints": [point("OarAP", 0, 0, 0)]}))
    root = group("origin", (8, 0, 8), (0, 0, 0), kids, {"attachmentpoints": [point("Center", 0, 0, 0)]})
    data = shape(textures, [root])
    data["animations"] = []
    save(f"shapes/entity/canoe/{name}.json", data)


def canoes():
    canoe("dugout", {"out": "game:block/wood/debarked/oak", "in": "game:block/wood/charred", "rim": "game:block/wood/debarked/oak"}, 1.8, False)
    canoe("birchbark", {"out": "game:block/wood/bark/birch", "in": "game:block/wood/debarked/birch", "rim": "game:block/wood/debarked/birch"}, .8, True)
    canoe("hide", {"out": "game:item/resource/hide/scraped", "in": "game:block/cloth/rawhide", "rim": "game:block/wood/debarked/oak"}, .8, True)


# --- Small items ------------------------------------------------------------------------------------------------------------

def items():
    bone = {"bone": "game:block/creature/bone-yellow", "string": "game:item/resource/string"}
    save("shapes/item/bonetool-awl.json", shape(bone, [
        box("grip", (7, 0, 9), (9, 1.6, 13), "bone"), box("shaft", (7.4, .3, 5), (8.6, 1.3, 9), "bone"), box("tip", (7.7, .5, 2.5), (8.3, 1.1, 5), "bone")]))
    save("shapes/item/bonetool-needle.json", shape(bone, [
        box("shaft", (7.7, 0, 4), (8.3, .5, 11), "bone"), box("eye1", (7.5, 0, 11), (7.8, .5, 12.6), "bone"), box("eye2", (8.2, 0, 11), (8.5, .5, 12.6), "bone"),
        box("end", (7.5, 0, 12.6), (8.5, .5, 13), "bone"), box("thread", (6, .1, 11.6), (8.2, .4, 12), "string")]))
    # Like the vanilla stone spear: lies along x with the point at +x end, so spear transforms and animations fit.
    save("shapes/item/harpoon.json", shape({"bone": "game:block/creature/bone-yellow", "string": "game:item/resource/string", "handle": "game:item/tool/handle"}, [
        box("handle1", (-10, .5, 7.2), (6, 2, 8.7), "handle"), box("handle2", (6, .5, 7.2), (21, 2, 8.7), "handle"),
        box("lash1", (18, .3, 7), (18.6, 2.2, 8.9), "string"), box("lash2", (19.2, .3, 7), (19.8, 2.2, 8.9), "string"),
        box("head", (20, .8, 7.5), (28, 1.7, 8.4), "bone"), box("tip", (28, 1, 7.7), (30, 1.5, 8.2), "bone"),
        box("barb1", (24, 1, 6.6), (25.8, 1.5, 7.5), "bone"), box("barb2", (26.4, 1, 6.8), (27.8, 1.5, 7.5), "bone")]))
    shell = {"shell": "game:block/creature/aquatic/seashell/plain", "string": "game:item/resource/string", "handle": "game:item/tool/handle"}
    antler = {"bone": "game:block/creature/bone-yellow", "string": "game:item/resource/string", "handle": "game:item/tool/handle"}
    lash = lambda name, x, z=7.2, y=0: box(name, (x, y - .2, z - .4), (x + .6, y + 1.7, z + 1.9), "string")
    # These lie like the vanilla stone knife, stone shovel and pickaxe, so that their transforms and animations fit.
    save("shapes/item/knife-shell.json", shape(shell, [
        box("handle", (3, 0, 7.5), (10, 1.5, 9), "handle"), lash("lash1", 7, 7.5), lash("lash2", 8.6, 7.5), box("hinge", (9.4, -.2, 8), (11, 1.7, 8.5), "shell"),
        *[box(f"rib{k}", (10, .2, 8 + k % 2 * .05), (14 - abs(k - 2) * .35, 1.4, 8.5 - k % 2 * .05), "shell", (10, .8, 8.2), (0, 0, (k - 2) * 17)) for k in range(5)]]))
    save("shapes/item/shovel-shell.json", shape(shell, [
        box("handle1", (-7, .5, 7.5), (8, 2, 9), "handle"), box("handle2", (8, .5, 7.5), (23, 2, 9), "handle"),
        lash("lash1", 20, 7.5, .5), lash("lash2", 21.6, 7.5, .5), box("hinge", (22.4, .7, 7), (24.6, 1.5, 9.5), "shell"),
        *[box(f"rib{k}", (23.5, .8 + k % 2 * .1, 7.5), (30 - abs(k - 2) * .6, 1.4 + k % 2 * .1, 9), "shell", (23.5, 1, 8.25), (0, (k - 2) * 15, 0)) for k in range(5)]]))
    save("shapes/item/pick-antler.json", shape(antler, [
        box("handle1", (-1, 0, 7.2), (8, 1.5, 8.7), "handle"), box("handle2", (8, 0, 7.2), (17, 1.5, 8.7), "handle"), lash("lash1", 13.6), lash("lash2", 16.2),
        box("beam", (14.4, -.1, 4), (16.2, 1.6, 12), "bone"),
        group("front", (15.3, .75, 4), (0, 14, 0), [box("front1", (-.75, -.7, -4), (.75, .7, .3), "bone"),
            group("front2", (0, 0, -4), (0, 20, 0), [box("fronttip", (-.5, -.5, -3), (.5, .5, .2), "bone"), box("frontpoint", (-.25, -.25, -4.4), (.25, .25, -3), "bone")])]),
        group("back", (15.3, .75, 12), (0, -16, 0), [box("back1", (-.7, -.6, -.3), (.7, .6, 3.2), "bone")]),
        group("tine", (16, .75, 10), (0, 58, 0), [box("tine1", (-.5, -.5, -3.2), (.5, .5, 0), "bone"), box("tine2", (-.25, -.25, -4.4), (.25, .25, -3.2), "bone")])]))
    hook = lambda x0, tex: [
        box("shank", (x0, 0, 5), (x0 + .5, .5, 10), tex), box("eye", (x0 - .2, 0, 4.4), (x0 + .7, .5, 5), tex),
        box("bend1", (x0, 0, 10), (x0 + 1.9, .5, 10.6), tex), box("bend2", (x0 + 1.5, 0, 8.2), (x0 + 1.9, .5, 10), tex), box("barb", (x0 + 1.1, .1, 8), (x0 + 1.5, .4, 8.7), tex)]
    save("shapes/item/fishhook-bone.json", shape({"hook": "game:block/creature/bone-yellow", "string": "game:item/resource/string"}, hook(7, "hook") + [
        box("knot", (6.7, -.1, 5.2), (7.8, .6, 5.8), "string"), box("line", (7.1, .1, 1.5), (7.4, .4, 5.4), "string")]))
    save("shapes/item/fishhook-shell.json", shape({"hook": "game:block/creature/bone-yellow", "shell": "game:block/creature/aquatic/seashell/plain", "string": "game:item/resource/string"}, hook(7, "hook") + [
        box("spoon", (6.1, .5, 5.4), (8.4, .8, 8.8), "shell"), box("spoon2", (6.6, .5, 8.8), (7.9, .8, 9.6), "shell"), box("spoon3", (6.7, .5, 4.8), (7.8, .8, 5.4), "shell"),
        box("line", (7.1, .1, 1.5), (7.4, .4, 5), "string")]))
    bark = {"bark": "game:block/wood/bark/birch", "in": "game:block/wood/debarked/birch"}
    for name, tex in (("birchbark", bark), ("innerbark", {"bark": "game:block/wood/debarked/baldcypress", "in": "game:block/wood/debarked/redwood"})):
        save(f"shapes/item/{name}.json", shape(tex, [
            box("a", (4, 0, 3), (11, .6, 13), "bark"), box("b", (5, .6, 4), (12, 1.2, 12.5), "in", (8, 1, 8), (0, 14, 0)),
            box("curl", (4, .5, 3), (5, 2, 13), "bark", (4, .5, 8), (0, 0, 20))]))
    save("shapes/item/rawhidestack.json", shape({"hide": "game:item/resource/hide/scraped"}, [
        box("a", (2, 0, 3), (14, .4, 13), "hide"), box("b", (3, .4, 4), (13, .7, 12), "hide", (8, .4, 8), (0, 9, 0))]))


if __name__ == "__main__":
    hidetent(); tipi(); leanto(); brush(); yurt(); bundles(); bedroll(); dryingrack(); canoes(); items()

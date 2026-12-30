"""Generate the Water Wheel Overhaul shapes (game 1.23 and later).

Outputs:
  <block dir>/waterwheel3m-bronze.json
      The game's 3m wheel, unchanged apart from game:-prefixed texture paths.
      The bronze wheel needs its own file because the mechanical power renderer
      keeps one mesh per shape (MechNetworkRenderer.AddDevice), not per block.
      Since 1.23 the wood, metal and hub looks come from the materials used
      (materialVariants), so the textures in the file are only defaults.
  <block dir>/waterwheel5m.json
      The large wheel, built here from boxes: 24 paddles, two rims of 24 pieces,
      8 spokes a side, an inner brace ring, metal straps and pegs. The shaft is the
      game's own (the axle still fits one block), the hubs are the game's hubs made
      bigger to match the large hub item.
  <block dir>/waterwheel5m-collision.json
      Plain boxes with the same group names, for the game's space check and for
      what players bump into.
  <item dir>/hub-large4way.json
      The game's small 4-way hub, made 1.5 times bigger.

The construction stage groups (MainOrigin/ORIGIN1WoodShaft ... ORIGIN7Paddles)
have the same names as in the game's wheel, so the same building stages work.

Usage:
  python tools/gen_waterwheel_shapes.py <game>/assets/survival/shapes \
      mods/WaterWheelOverhaul/assets/waterwheeloverhaul/shapes
"""
import copy
import json
import math
import os
import sys

FACES = ("north", "east", "south", "west", "up", "down")
HIDDEN = {f: {"texture": "#metal", "uv": [0, 0, 0, 0], "enabled": False} for f in FACES}

# Large wheel layout, in voxels (16 to a block) from the centre of the axle.
R_OUT = 39.5       # paddle tips: the wheel is just under 5 blocks across
R_RIM_IN, R_RIM_OUT = 29.0, 35.0
R_SPOKE_IN, R_SPOKE_OUT = 4.5, 30.0
R_BRACE = 16.0
RIM_X = (5.0, 6.5)        # each rim sits this far either side of the middle
SPOKE_X = (4.5, 7.0)
PADDLE_X = 5.0            # paddles run from -5 to +5, between the rims
N_PADDLES, N_RIM, N_SPOKES = 24, 24, 8
HUB_SCALE = 1.5


def r4(v):
    return round(v, 4)


def uv_for(w, h, seed):
    """A uv rectangle of w by h (clamped to the 16x16 texture), shifted by seed."""
    w, h = min(w, 16), min(h, 16)
    u = (seed * 3.5) % max(16 - w, 0.5) if w < 16 else 0
    v = (seed * 5.5) % max(16 - h, 0.5) if h < 16 else 0
    return [r4(u), r4(v), r4(u + w), r4(v + h)]


def box(name, frm, to, texture, rot_x=0.0, origin=(0, 0, 0), seed=0, long_axis_y=False):
    sx, sy, sz = (to[i] - frm[i] for i in range(3))
    dims = {"north": (sx, sy), "south": (sx, sy), "east": (sz, sy), "west": (sz, sy), "up": (sx, sz), "down": (sx, sz)}
    faces = {}
    for i, f in enumerate(FACES):
        w, h = dims[f]
        face = {"texture": "#" + texture}
        if long_axis_y and f not in ("up", "down"):
            # wood grain along the length of spokes and braces
            face["uv"] = uv_for(h, w, seed + i)
            face["rotation"] = 90
        else:
            face["uv"] = uv_for(w, h, seed + i)
        faces[f] = face
    el = {"name": name, "from": [r4(c) for c in frm], "to": [r4(c) for c in to], "faces": faces,
          "rotationOrigin": [r4(c) for c in origin]}
    if rot_x:
        el["rotationX"] = r4(rot_x)
    return el


def radial(name, x0, x1, r0, r1, half_w, texture, angle, seed=0, long_axis_y=True):
    """A box from radius r0 to r1 pointing up, turned by angle degrees round the axle."""
    return box(name, [x0, r0, -half_w], [x1, r1, half_w], texture, angle, (x0, 0, 0), seed, long_axis_y)


def group(name, children):
    return {"name": name, "from": [0, 0, 0], "to": [0, 0, 0], "faces": copy.deepcopy(HIDDEN),
            "rotationOrigin": [0, 0, 0], "children": children}


def sides():
    """(label, x range) for the west and east halves of the wheel."""
    return (("West", (-RIM_X[1], -RIM_X[0]), (-SPOKE_X[1], -SPOKE_X[0])),
            ("East", (RIM_X[0], RIM_X[1]), (SPOKE_X[0], SPOKE_X[1])))


def large_wheel(shaft, hubs, collision=False):
    spokes, rims, braces, straps, paddles = [], [], [], [], []
    rim_half = R_RIM_OUT * math.tan(math.pi / N_RIM) + 0.3
    brace_half = R_BRACE * math.tan(math.pi / N_SPOKES) + 0.6
    for label, (rx0, rx1), (sx0, sx1) in sides():
        for i in range(N_SPOKES):
            a = i * 360 / N_SPOKES
            spokes.append(radial(f"Spoke{label}{i+1}", sx0, sx1, R_SPOKE_IN, R_SPOKE_OUT, 1.25, "wood", a, i))
            # inner ring, halfway between two spokes
            braces.append(radial(f"Brace{label}{i+1}", sx0 + 0.3, sx1 - 0.3, R_BRACE - 1.6, R_BRACE,
                                 brace_half, "wood", a + 180 / N_SPOKES, i + 3, long_axis_y=False))
            if not collision:
                # metal straps where spoke meets rim and where spoke meets brace ring
                ox = sx0 - 0.25 if label == "West" else sx1
                straps.append(radial(f"StrapRim{label}{i+1}", ox, ox + 0.25, R_RIM_IN - 1.5, R_RIM_OUT - 1.0, 1.6, "metal", a, i))
                straps.append(radial(f"StrapBrace{label}{i+1}", ox, ox + 0.25, R_BRACE - 2.5, R_BRACE + 0.8, 1.5, "metal", a, i + 7))
        for i in range(N_RIM):
            a = i * 360 / N_RIM
            rims.append(radial(f"Rim{label}{i+1:02d}", rx0, rx1, R_RIM_IN, R_RIM_OUT, rim_half, "wood", a, i, long_axis_y=False))
    if not collision:
        # pegs through both rims, one at each spoke
        for i in range(N_SPOKES):
            a = i * 360 / N_SPOKES
            rims.append(radial(f"Peg{i+1}", -RIM_X[1] - 1.0, RIM_X[1] + 1.0, R_RIM_IN + 2.4, R_RIM_IN + 3.6, 0.6, "wood", a, i))
    for i in range(N_PADDLES):
        a = (i + 0.5) * 360 / N_PADDLES
        paddles.append(radial(f"Paddle{i+1:02d}", -PADDLE_X, PADDLE_X, R_RIM_IN + 1.0, R_OUT, 0.6, "wood", a, i, long_axis_y=False))
        if not collision:
            # a metal band across the outer end of each paddle
            paddles.append(radial(f"PaddleBand{i+1:02d}", -PADDLE_X - 0.1, PADDLE_X + 0.1, R_OUT - 1.2, R_OUT - 0.4, 0.75, "metal", a, i))

    children = [shaft, hubs, group("ORIGIN3Spokes", spokes), group("ORIGIN4Rims", rims), group("ORIGIN5Braces", braces)]
    if not collision:
        children.append(group("ORIGIN6NailsStrips", straps))
    children.append(group("ORIGIN7Paddles", paddles))
    root = {"name": "MainOrigin", "from": [8, 8, 8], "to": [8, 8, 8], "faces": copy.deepcopy(HIDDEN),
            "rotationOrigin": [8, 8, 8], "children": children}
    return root


def strip_faces(el):
    """Collision shapes are never drawn, so like the game's they carry no faces."""
    el.pop("faces", None)
    for c in el.get("children", []):
        strip_faces(c)
    return el


def find(el, name):
    if el["name"] == name:
        return el
    for c in el.get("children", []):
        hit = find(c, name)
        if hit:
            return hit
    return None


def scale_yz(elements, k, top=True):
    for el in elements:
        for key in ("from", "to", "rotationOrigin"):
            if key in el:
                v = el[key]
                el[key] = [v[0], r4(v[1] * k), r4(v[2] * k)]
        scale_yz(el.get("children", []), k, False)


def scale_all(elements, k, centre, top=True):
    for el in elements:
        for key in ("from", "to", "rotationOrigin"):
            if key in el:
                v = el[key]
                c = centre if top else (0, 0, 0)
                el[key] = [r4(c[i] + (v[i] - c[i]) * k) for i in range(3)]
        scale_all(el.get("children", []), k, centre, False)


def prefix_textures(shape):
    for key, path in shape.get("textures", {}).items():
        if ":" not in path:
            shape["textures"][key] = "game:" + path


def load(path):
    with open(path, encoding="utf-8-sig") as f:
        shape = json.load(f)
    shape.pop("editor", None)
    return shape


def write(shape, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        json.dump(shape, f, separators=(",", ":"))
    print("wrote", path)


def main(game_shapes, outdir):
    small = load(os.path.join(game_shapes, "block/wood/mechanics/waterwheel3m.json"))
    prefix_textures(small)
    if [el["name"] for el in small["elements"]] != ["MainOrigin"]:
        raise SystemExit("unexpected root elements in the game's 3m wheel")
    write(small, os.path.join(outdir, "block/waterwheel3m-bronze.json"))

    root3 = small["elements"][0]
    shaft = copy.deepcopy(find(root3, "ORIGIN1WoodShaft"))
    hubs = copy.deepcopy(find(root3, "ORIGIN2Hubs"))
    scale_yz(hubs.get("children", []), HUB_SCALE)
    large = {k: v for k, v in small.items() if k != "elements"}
    large["elements"] = [large_wheel(shaft, hubs)]
    large["animations"] = []
    write(large, os.path.join(outdir, "block/waterwheel5m.json"))

    # Collision: the game's 3m collision shaft and hub boxes, our boxes for the rest.
    coll3 = load(os.path.join(game_shapes, "block/wood/mechanics/waterwheel3m-collision.json"))
    croot = coll3["elements"][0]
    cshaft = copy.deepcopy(find(croot, "ORIGIN1WoodShaft"))
    chubs = copy.deepcopy(find(croot, "ORIGIN2Hubs"))
    scale_yz(chubs.get("children", []), HUB_SCALE)
    coll = {"elements": [strip_faces(large_wheel(cshaft, chubs, collision=True))]}
    write(coll, os.path.join(outdir, "block/waterwheel5m-collision.json"))

    hub = load(os.path.join(game_shapes, "item/part/hub-light4way.json"))
    prefix_textures(hub)
    scale_all(hub["elements"], HUB_SCALE, (8, 0, 8))
    write(hub, os.path.join(outdir, "item/hub-large4way.json"))


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    main(sys.argv[1], sys.argv[2])

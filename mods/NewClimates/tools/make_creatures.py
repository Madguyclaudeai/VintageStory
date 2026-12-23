"""Writes the shapes of the gator and the frog. Run from the mod folder: python3 tools/make_creatures.py

Units are sixteenths of a block; the head points to -x, as the game expects. Boxes are given in absolute
coordinates around the middle of the animal and turned into the game's nested ones.
"""
import json
import os

OUT = "assets/newclimates/shapes"
TEX = 32


class Box:
    def __init__(self, name, a, b, pivot=None, tex="back", top=None, bottom=None, children=()):
        self.name, self.a, self.b, self.tex = name, a, b, tex
        self.pivot = pivot or [(p + q) / 2 for p, q in zip(a, b)]
        self.top, self.bottom, self.children = top or tex, bottom or tex, list(children)

    def json(self, parent=(0, 0, 0)):
        def rel(p):
            return [round(p[i] - parent[i], 3) for i in range(3)]
        w, h, d = (self.b[i] - self.a[i] for i in range(3))

        def face(u, v, tex):
            k = 1.5
            u0 = sum(map(ord, self.name)) % 7
            return {"texture": "#" + tex, "uv": [u0, u0, min(TEX, round(u0 + u * k, 2)), min(TEX, round(u0 + v * k, 2))]}
        return {
            "name": self.name, "from": rel(self.a), "to": rel(self.b), "rotationOrigin": rel(self.pivot),
            "faces": {
                "north": face(w, h, self.tex), "south": face(w, h, self.tex), "east": face(d, h, self.tex), "west": face(d, h, self.tex),
                "up": face(w, d, self.top), "down": face(w, d, self.bottom)},
            "children": [c.json(self.a) for c in self.children]}


def anim(code, frames, keys, stop="EaseOut", end="Repeat"):
    """keys: {frame: {element: (rx, ry, rz) or (rx, ry, rz, ox, oy, oz)}}"""
    def el(v):
        r = dict(zip(("rotationX", "rotationY", "rotationZ"), map(float, v[:3])))
        if len(v) > 3:
            r.update(zip(("offsetX", "offsetY", "offsetZ"), map(float, v[3:])))
        return r
    return {"name": code, "code": code, "quantityframes": frames, "onActivityStopped": stop, "onAnimationEnd": end,
            "keyframes": [{"frame": f, "elements": {n: el(v) for n, v in e.items()}} for f, e in sorted(keys.items())]}


def shape(path, textures, root, anims):
    doc = {"editor": {"allAngles": True, "entityTextureMode": False}, "textureWidth": TEX, "textureHeight": TEX,
           "textureSizes": {k: [TEX, TEX] for k in textures}, "textures": textures,
           "elements": [{"name": "origin", "from": [8, 0, 8], "to": [8, 0, 8], "rotationOrigin": [8, 0, 8], "faces": {}, "children": [root.json()]}],
           "animations": anims}
    os.makedirs(os.path.dirname(f"{OUT}/{path}"), exist_ok=True)
    with open(f"{OUT}/{path}", "w") as f:
        json.dump(doc, f, indent="\t")


def gator():
    def leg(name, x, side):
        z = 3.5 * side
        z0, z1 = sorted((z, z + 3.6 * side))
        foot0, foot1 = sorted((z + 1.8 * side, z + 4.4 * side))
        return Box(name, [x - 1.5, 1.6, z0], [x + 1.5, 4.6, z1], [x, 4, z], "back", bottom="belly", children=[
            Box(name + "foot", [x - 2.6, 0, foot0], [x + 1.2, 1.9, foot1], [x, 1.9, z + 3 * side], "back", bottom="belly")])

    def ridges(name, x0, x1, y, z, n):
        step = (x1 - x0) / n
        return [Box(f"{name}{i}{'ab'[s > 0]}", [x0 + i * step + .2, y, s * z - .45], [x0 + (i + .7) * step, y + 1, s * z + .45])
                for i in range(n) for s in (-1, 1)]

    teeth = [Box(f"tooth{i}{'ab'[s > 0]}", [-24.4 + i * 2.3, 2.9, s * 2.2 - .25], [-23.8 + i * 2.3, 3.7, s * 2.2 + .25], tex="tooth") for i in range(4) for s in (-1, 1)]
    eyes = [Box("eyebump" + "ab"[s > 0], [-15.8, 6.4, s * 1.9 - .9], [-13.4, 7.7, s * 1.9 + .9], children=[
        Box("eye" + "ab"[s > 0], [-15.3, 6.7, s * 2.6 - .3], [-14.1, 7.4, s * 2.6 + .3], tex="eye")]) for s in (-1, 1)]
    jaw = Box("jaw", [-25, 2, -2.4], [-12, 3.4, 2.4], [-12, 3.4, 0], "belly", top="mouth")
    snout = Box("snout", [-26, 3.4, -2.3], [-16, 5.2, 2.3], [-16, 4.4, 0], "back", bottom="mouth", children=teeth + [
        Box("nostrils", [-25.8, 5.2, -1.2], [-24, 5.9, 1.2])])
    head = Box("head", [-16.5, 3.2, -3.2], [-11, 6.6, 3.2], [-11, 4.6, 0], "back", bottom="belly", children=eyes + [snout, jaw])
    neck = Box("neck", [-12, 2.2, -3.5], [-8, 7, 3.5], [-8, 4.6, 0], "back", bottom="belly", children=[head] + ridges("neckridge", -11.5, -8.5, 7, 1.2, 2))
    tail3 = Box("tail3", [19, 3.3, -.9], [27, 6, .9], [19, 4.6, 0], bottom="belly", children=[Box("tailfin3", [19, 6, -.35], [26, 7.2, .35])])
    tail2 = Box("tail2", [13, 2.9, -1.9], [20, 6.6, 1.9], [13, 4.6, 0], bottom="belly", children=[tail3, Box("tailfin2", [13.5, 6.6, -.4], [19.5, 7.9, .4])])
    tail1 = Box("tail1", [7, 2.4, -3], [14, 7.1, 3], [7, 4.6, 0], bottom="belly", children=[tail2] + ridges("tailridge", 8, 13.6, 7.1, 1.3, 3))
    body = Box("body", [-9, 1.8, -4.5], [8, 7.6, 4.5], [0, 4.6, 0], "back", bottom="belly",
               children=[neck, tail1, leg("legfr", -6, -1), leg("legfl", -6, 1), leg("legbr", 5, -1), leg("legbl", 5, 1)] + ridges("backridge", -8, 7.5, 7.6, 1.5, 6) + ridges("sideridge", -7, 7, 7.3, 3.2, 5))

    # Flat on the belly with the legs along the body, everything in line: a log.
    lie = {"body": (0, 0, 0, 0, -1.8, 0), "neck": (0, 0, 0), "head": (0, 0, 0), "jaw": (0, 0, 0), "tail1": (0, 0, 0), "tail2": (0, 0, 0), "tail3": (0, 0, 0),
           "legfr": (0, 75, 0, 0, 1, 2.6), "legfl": (0, -75, 0, 0, 1, -2.6), "legbr": (0, 75, 0, 0, 1, 2.6), "legbl": (0, -75, 0, 0, 1, -2.6)}

    def gait(frames, swing, sway, lift=0):
        half, q = frames // 2, frames // 4
        keys = {}
        for f, s in ((0, 1), (half, -1)):
            keys[f] = {"legfr": (0, swing * s, 0), "legbl": (0, -swing * s, 0), "legfl": (0, swing * s, 0), "legbr": (0, -swing * s, 0),
                       "body": (0, sway * s * .4, 0, 0, lift, 0), "neck": (0, -sway * s * .5, 0), "tail1": (0, -sway * s, 0), "tail2": (0, sway * s * .3, 0), "tail3": (0, sway * s, 0)}
        for f, s in ((q, 1), (half + q, -1)):
            keys[f] = {"legfr": (12 * s, 0, 0), "legbl": (12 * s, 0, 0), "legfl": (12 * s, 0, 0), "legbr": (12 * s, 0, 0),
                       "tail2": (0, -sway * s, 0), "tail3": (0, -sway * s * .6, 0)}
        return keys

    swim = {}
    for f, s in ((0, 1), (10, 0), (20, -1), (30, 0)):
        d = 1 if f == 10 else -1
        e = {k: v for k, v in lie.items() if k.startswith("leg")}
        e.update({"body": (0, 4 * s, 0), "neck": (0, -4 * s, 0), "tail1": (0, -14 * s, 0), "tail2": (0, -16 * (s or d) * (1 if s else .8), 0), "tail3": (0, 18 * s if s else -14 * d, 0)})
        swim[f] = e

    anims = [
        anim("idle", 60, {0: {"tail1": (0, 0, 0), "tail2": (0, 2, 0), "tail3": (0, 4, 0), "neck": (0, 0, 0), "body": (0, 0, 0, 0, 0, 0)},
                          30: {"tail1": (0, 3, 0), "tail2": (0, 5, 0), "tail3": (0, -3, 0), "neck": (0, 0, -2), "body": (0, 0, 0, 0, .15, 0)}}),
        anim("lie", 30, {0: lie}),
        anim("walk", 40, gait(40, 22, 7)),
        anim("run", 20, gait(20, 32, 12, .8)),
        anim("swim", 40, swim),
        anim("threat", 60, {0: {"jaw": (0, 0, 0), "head": (0, 0, 0)}, 12: {"jaw": (0, 0, 24), "head": (0, 0, -14)}, 46: {"jaw": (0, 0, 26), "head": (0, 0, -15)}, 59: {"jaw": (0, 0, 0), "head": (0, 0, 0)}}, end="Stop"),
        anim("attack", 24, {0: {"jaw": (0, 0, 0), "head": (0, 0, 0), "neck": (0, 0, 0), "body": (0, 0, 0, 0, 0, 0)},
                            8: {"jaw": (0, 0, 38), "head": (0, 0, -24), "neck": (0, 0, -8), "body": (0, 0, -4, 2, 0, 0)},
                            13: {"jaw": (0, 0, 0), "head": (0, 0, 4), "neck": (0, 0, 2), "body": (0, 0, 0, -6, 0, 0)},
                            17: {"head": (20, 0, 2), "neck": (0, 14, 0)}, 23: {"jaw": (0, 0, 0), "head": (0, 0, 0), "neck": (0, 0, 0), "body": (0, 0, 0, 0, 0, 0)}}, end="Stop"),
        anim("hurt", 12, {0: {"neck": (0, 0, 0), "tail1": (0, 0, 0)}, 4: {"neck": (0, 12, -8), "tail1": (0, 14, 0)}, 11: {"neck": (0, 0, 0), "tail1": (0, 0, 0)}}, end="Stop"),
        anim("die", 40, {0: {"body": (0, 0, 0, 0, 0, 0)}, 18: {"body": (110, 0, 0, 0, 1.2, 0), "jaw": (0, 0, 20), "tail1": (0, 10, 0)},
                         39: {"body": (180, 0, 0, 0, -1.4, 0), "jaw": (0, 0, 10), "tail1": (0, 6, 0), "tail2": (0, 10, 0), "legfr": (-30, 0, 0), "legfl": (30, 0, 0), "legbr": (-30, 0, 0), "legbl": (30, 0, 0)}}, stop="PlayTillEnd", end="Hold"),
    ]
    shape("entity/gator.json", {k: f"newclimates:entity/gator/{k}" for k in ("back", "belly", "mouth", "tooth", "eye")}, body, anims)


def frog():
    def hind(n, s):
        z0, z1 = sorted((1.3 * s, 2.6 * s))
        return Box("hind" + n, [.2, .5, z0], [2.6, 1.9, z1], [1.8, 1.2, 1.6 * s], "skin", bottom="belly", children=[
            Box("foot" + n, [-.6, 0, min(1.5 * s, 3 * s)], [2.2, .5, max(1.5 * s, 3 * s)], [2.2, .4, 2 * s], "skin")])

    def fore(n, s):
        z0, z1 = sorted((1 * s, 1.8 * s))
        return Box("fore" + n, [-1.8, 0, z0], [-1, 1.4, z1], [-1.4, 1.4, 1.2 * s], "skin", bottom="belly")
    eyes = [Box("eye" + n, [-3, 2.7, min(.6 * s, 1.5 * s)], [-2, 3.6, max(.6 * s, 1.5 * s)], tex="eye", top="skin") for n, s in (("a", -1), ("b", 1))]
    head = Box("head", [-3.6, 1.1, -1.5], [-1.4, 2.9, 1.5], [-1.5, 1.8, 0], "skin", bottom="belly", children=eyes + [Box("throat", [-3.2, .7, -1], [-1.6, 1.2, 1], tex="belly")])
    body = Box("body", [-1.6, .7, -1.7], [2.2, 2.6, 1.7], [.4, 1.4, 0], "skin", bottom="belly", children=[head, hind("a", -1), hind("b", 1), fore("a", -1), fore("b", 1)])
    sit = {"body": (0, 0, -14, 0, .3, 0)}
    hop = {0: dict(sit, hinda=(0, 0, 0), hindb=(0, 0, 0), forea=(0, 0, 0), foreb=(0, 0, 0), foota=(0, 0, 0), footb=(0, 0, 0)),
           5: {"body": (0, 0, -24, 0, 3.4, 0), "hinda": (0, 0, 75), "hindb": (0, 0, 75), "foota": (0, 0, 60), "footb": (0, 0, 60), "forea": (0, 0, 40), "foreb": (0, 0, 40)},
           10: {"body": (0, 0, 8, 0, 2.6, 0), "hinda": (0, 0, 50), "hindb": (0, 0, 50), "foota": (0, 0, 40), "footb": (0, 0, 40), "forea": (0, 0, -30), "foreb": (0, 0, -30)},
           15: dict(sit, hinda=(0, 0, 0), hindb=(0, 0, 0), forea=(0, 0, 0), foreb=(0, 0, 0), foota=(0, 0, 0), footb=(0, 0, 0))}
    anims = [
        anim("idle", 40, {0: dict(sit, throat=(0, 0, 0, 0, 0, 0)), 20: {"body": (0, 0, -15, 0, .35, 0), "throat": (0, 0, 0, -.1, -.35, 0)}}),
        anim("hop", 24, hop),
        anim("swim", 20, {0: {"body": (0, 0, 0), "hinda": (0, 0, 20), "hindb": (0, 0, 20)}, 8: {"body": (0, 0, 0), "hinda": (0, 0, 90), "hindb": (0, 0, 90)}, 14: {"hinda": (0, 0, 60), "hindb": (0, 0, 60)}}),
        anim("hurt", 8, {0: {"body": (0, 0, 0)}, 3: {"body": (0, 20, 0)}, 7: {"body": (0, 0, 0)}}, end="Stop"),
        anim("die", 16, {0: {"body": (0, 0, 0, 0, 0, 0)}, 15: {"body": (180, 0, 0, 0, .3, 0)}}, stop="PlayTillEnd", end="Hold"),
    ]
    shape("entity/frog.json", {"skin": "newclimates:entity/frog/green", "belly": "newclimates:entity/frog/belly", "eye": "newclimates:entity/frog/eye"}, body, anims)


def opal():
    """A rough lens-shaped stone for the opal item."""
    def b(a, c, t):
        return Box("opal" + str(len(t)) + str(int(a[1] * 10)), a, c, tex="opal").json()
    parts = [b([5.5, 0, 6], [10.5, 1.5, 10], "a"), b([6.2, 1.5, 6.6], [9.8, 2.6, 9.4], "a"), b([5, .4, 7], [11, 1.1, 9.2], "a")]
    with open(f"{OUT}/item/opal.json", "w") as f:
        json.dump({"textureWidth": TEX, "textureHeight": TEX, "textures": {"opal": "newclimates:item/opal"}, "elements": parts}, f, indent="\t")


if __name__ == "__main__":
    os.makedirs(OUT + "/item", exist_ok=True)
    gator()
    frog()
    opal()

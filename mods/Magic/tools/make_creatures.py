#!/usr/bin/env python3
"""Writes the shapes, animations and entity files of the creatures. All models here are original.
Run from the mod folder: python3 tools/make_creatures.py [preview.png] (the preview needs Pillow)."""
import json, math, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "assets" / "magic"
BODY = {"fire": "golem", "earth": "golem", "water": "stag", "life": "stag", "frost": "stag", "air": "wisp", "light": "wisp", "shadow": "wisp"}
STONE = {"fire": "game:block/stone/rock/basalt1", "earth": "game:block/stone/rock/sandstone1"}


def box(name, at, size, tex, pivot=None, rot=(0, 0, 0), children=()):
    """A part. Positions count from the corner of its parent; creatures look toward -x."""
    dx, dy, dz = size

    def face(w, h):
        return {"texture": "#" + tex, "uv": [0, 0, round(min(16, max(1, w)), 2), round(min(16, max(1, h)), 2)]}
    e = {"name": name, "from": list(at), "to": [round(a + s, 3) for a, s in zip(at, size)],
         "rotationOrigin": list(pivot or [round(a + s / 2, 3) for a, s in zip(at, size)]),
         "faces": {"north": face(dx, dy), "south": face(dx, dy), "east": face(dz, dy), "west": face(dz, dy), "up": face(dx, dz), "down": face(dx, dz)}}
    for axis, r in zip("XYZ", rot):
        if r:
            e["rotation" + axis] = r
    if children:
        e["children"] = list(children)
    return e


def anim(code, frames, poses, stop="EaseOut", end="Repeat"):
    """poses: frame -> part -> (rotX, rotY, rotZ[, offX, offY, offZ])"""
    keys = []
    for frame, parts in sorted(poses.items()):
        elements = {}
        for part, v in parts.items():
            v = tuple(v) + (0,) * (6 - len(v))
            elements[part] = {"offsetX": v[3], "offsetY": v[4], "offsetZ": v[5], "rotationX": v[0], "rotationY": v[1], "rotationZ": v[2]}
        keys.append({"frame": frame, "elements": elements})
    return {"name": code, "code": code, "quantityframes": frames, "onActivityStopped": stop, "onAnimationEnd": end, "keyframes": keys}


def gait(frames, swing, legs, extra):
    """Legs swing in turn: legs is a list of (name, phase 0 or 1)."""
    poses = {}
    for k in range(4):
        f = k * frames // 4
        s = math.sin(k * math.pi / 2)
        poses[f] = {n: (0, 0, round(swing * s * (1 if p == 0 else -1), 1)) for n, p in legs}
        for n, v in extra(k).items():
            poses[f][n] = v
    return poses


def golem():
    crystal = lambda n, at, size, rot: box(n, at, size, "crystal", rot=rot)
    arm = lambda n, z: box(n, (1.2, -3, z), (3, 7.5, 3), "stone", pivot=(2.7, 3.5, z + 1.5), children=[
        box(n + " fist", (-0.6, -3.4, -0.6), (4.2, 4, 4.2), "stone"), crystal(n + " spike", (1, 6.8, 0.9), (1.4, 3, 1.4), (0, 45, 0))])
    leg = lambda n, z: box(n, (6.2, 0, z), (3.6, 7, 3.6), "stone", pivot=(8, 7, z + 1.8), children=[box(n + " foot", (-1.2, 0, -0.3), (5, 1.6, 4.2), "stone")])
    torso = box("torso", (5, 7, 3), (6, 9, 10), "stone", pivot=(8, 7, 8), children=[
        crystal("heart", (-0.5, 3, 3.4), (1.6, 3.2, 3.2), (0, 0, 0)),
        box("head", (0.2, 8.4, 3), (4, 3.6, 4), "stone", pivot=(3, 9, 5), children=[box("eyes", (-0.2, 1.4, 0.7), (0.4, 0.9, 2.6), "crystal")]),
        crystal("back1", (4.6, 5, 2), (2, 7, 2), (0, 45, -28)), crystal("back2", (4.6, 4, 6), (1.6, 5.4, 1.6), (0, 45, -38)),
        arm("arm r", -3.2), arm("arm l", 10.2)])
    legs = [("leg r", 0), ("leg l", 1)]
    walk = lambda k: {"arm r": (0, 0, [0, -22, 0, 22][k]), "arm l": (0, 0, [0, 22, 0, -22][k]), "torso": (0, [0, 4, 0, -4][k], 3, 0, [0, -0.3, 0, -0.3][k])}
    run = lambda k: {"arm r": (0, 0, [0, -45, 0, 45][k]), "arm l": (0, 0, [0, 45, 0, -45][k]), "torso": (0, [0, 7, 0, -7][k], 12, 0, [0, -0.5, 0, -0.5][k])}
    return [torso, leg("leg r", 3.4), leg("leg l", 9)], [
        anim("idle", 90, {0: {"torso": (0, 0, 0), "arm r": (3, 0, 0), "arm l": (-3, 0, 0), "head": (0, 0, 0)}, 45: {"torso": (0, 0, 2, 0, -0.2), "arm r": (6, 0, 2), "arm l": (-6, 0, 2), "head": (0, 8, 0)}}),
        anim("walk", 48, gait(48, 24, legs, walk)), anim("run", 32, gait(32, 38, legs, run)),
        anim("attack", 30, {0: {"arm r": (0, 0, 0), "arm l": (0, 0, 0), "torso": (0, 0, 0)}, 12: {"arm r": (0, 0, -150), "arm l": (0, 0, -150), "torso": (0, 0, -12)}, 18: {"arm r": (0, 0, -40), "arm l": (0, 0, -40), "torso": (0, 0, 22)}, 29: {"arm r": (0, 0, 0), "arm l": (0, 0, 0), "torso": (0, 0, 0)}}, "PlayTillEnd", "Stop"),
        anim("die", 40, {0: {"torso": (0, 0, 0)}, 22: {"torso": (0, 0, 70, -2, -5), "head": (0, 0, 20), "arm r": (20, 0, -30), "arm l": (-20, 0, -30)}, 39: {"torso": (0, 0, 86, -2, -6.2), "head": (0, 0, 30), "arm r": (30, 0, -40), "arm l": (-30, 0, -40)}}, "PlayTillEnd", "Hold")]


def stag():
    leg = lambda n, x, z: box(n, (x, -6.6, z), (1.5, 7, 1.5), "hide", pivot=(x + 0.7, 0, z + 0.7), children=[box(n + " hoof", (-0.15, 0, -0.15), (1.8, 1.3, 1.8), "crystal")])
    antler = lambda n, z, s: box(n, (1, 2.6, z), (0.8, 4.4, 0.8), "crystal", pivot=(1.4, 2.6, z + 0.4), rot=(28 * s, 0, -14), children=[
        box(n + " fork", (-0.1, 2.4, 0.1), (0.6, 2.6, 0.6), "crystal", pivot=(0.2, 2.4, 0.4), rot=(0, 0, 46)), box(n + " tip", (0.2, 3.6, 0.1), (0.5, 2.2, 0.5), "crystal", pivot=(0.4, 3.6, 0.4), rot=(0, 0, -34))])
    body = box("body", (3.5, 6.6, 5.7), (9, 4.8, 4.6), "hide", pivot=(8, 9, 8), children=[
        box("ridge1", (2, 4.6, 1.8), (1, 1.8, 1), "crystal", rot=(0, 45, 0)), box("ridge2", (4.4, 4.6, 1.8), (1, 1.4, 1), "crystal", rot=(0, 45, 0)), box("ridge3", (6.6, 4.6, 1.8), (0.9, 1, 0.9), "crystal", rot=(0, 45, 0)),
        box("neck", (-1.2, 2.2, 1.1), (2.6, 6, 2.4), "hide", pivot=(0.6, 3, 2.3), rot=(0, 0, 24), children=[
            box("head", (-2.4, 4.6, -0.2), (4.4, 2.6, 2.8), "hide", pivot=(1.4, 5, 1.2), rot=(0, 0, -20), children=[
                box("muzzle", (-1.4, 0.2, 0.5), (1.6, 1.5, 1.8), "hide"), box("eye r", (1, 1.4, -0.08), (0.7, 0.7, 0.2), "crystal"), box("eye l", (1, 1.4, 2.68), (0.7, 0.7, 0.2), "crystal"),
                antler("antler r", 0.1, -1), antler("antler l", 1.9, 1)])]),
        box("tail", (8.6, 2.6, 1.7), (1.8, 2, 1.2), "crystal", pivot=(8.8, 4.2, 2.3), rot=(0, 0, -26)),
        leg("leg fr", 0.7, 0.1), leg("leg fl", 0.7, 3), leg("leg br", 6.8, 0.1), leg("leg bl", 6.8, 3)])
    legs = [("leg fr", 0), ("leg fl", 1), ("leg br", 1), ("leg bl", 0)]
    gallop = [("leg fr", 0), ("leg fl", 0), ("leg br", 1), ("leg bl", 1)]
    return [body], [
        anim("idle", 120, {0: {"neck": (0, 0, 0), "head": (0, 0, 0), "tail": (0, 0, 0)}, 40: {"neck": (0, 6, 3), "head": (0, 10, 0), "tail": (0, 14, 0)}, 80: {"neck": (0, -5, 0), "head": (0, -8, 3), "tail": (0, -14, 0)}}),
        anim("graze", 100, {0: {"neck": (0, 0, 0), "head": (0, 0, 0)}, 25: {"neck": (0, 0, 96), "head": (0, 0, -36)}, 50: {"neck": (0, 4, 92), "head": (0, 0, -30)}, 75: {"neck": (0, 0, 96), "head": (0, 0, -36)}, 99: {"neck": (0, 0, 0), "head": (0, 0, 0)}}, "EaseOut", "Stop"),
        anim("walk", 48, gait(48, 22, legs, lambda k: {"neck": (0, 0, [0, 4, 0, 4][k]), "body": (0, 0, 0, 0, [0, -0.2, 0, -0.2][k])})),
        anim("run", 28, gait(28, 46, gallop, lambda k: {"neck": (0, 0, [10, 18, 10, 4][k]), "body": (0, 0, [0, 5, 0, -5][k], 0, [0, 0.8, 0, -0.3][k])})),
        anim("attack", 28, {0: {"neck": (0, 0, 0), "head": (0, 0, 0), "body": (0, 0, 0)}, 9: {"neck": (0, 0, -14), "head": (0, 0, 30), "body": (0, 0, -8)}, 16: {"neck": (0, 0, 50), "head": (0, 0, 40), "body": (0, 0, 8, -1.6)}, 27: {"neck": (0, 0, 0), "head": (0, 0, 0), "body": (0, 0, 0)}}, "PlayTillEnd", "Stop"),
        anim("die", 36, {0: {"body": (0, 0, 0)}, 20: {"body": (80, 0, 0, 0, -3.6), "neck": (0, 0, 16)}, 35: {"body": (88, 0, 0, 0, -4.2), "neck": (0, 0, 24)}}, "PlayTillEnd", "Hold")]


def wisp():
    core = box("core", (6, 9, 6), (4, 4, 4), "crystal", pivot=(8, 11, 8), rot=(45, 0, 35), children=[box("glow", (1, 1, 1), (2, 2, 2), "pearl")])
    ring = box("ring", (7.9, 10.9, 7.9), (0.2, 0.2, 0.2), "pearl", pivot=(8, 11, 8), children=[
        box("shard1", (-4.4, -0.8, -0.4), (1, 2.4, 1), "crystal", rot=(0, 45, 12)), box("shard2", (1.9, -1.1, 3.1), (1, 2.6, 1), "crystal", rot=(12, 45, 0)), box("shard3", (1.9, -0.6, -4.1), (1, 2, 1), "crystal", rot=(-12, 45, 0))])
    trail = box("trail", (7.4, 4.6, 7.4), (1.2, 3.6, 1.2), "crystal", pivot=(8, 8.2, 8), rot=(0, 45, 0), children=[box("trail end", (0.3, -2, 0.3), (0.6, 2, 0.6), "pearl", pivot=(0.6, 0, 0.6))])
    spin = lambda frames, lean: {round(k * frames / 4): {"ring": (0, k * 90 if k < 4 else 359.9, 0, 0, [0, 0.8, 0, -0.8][k % 4]), "core": (0, k * 90 if k < 4 else 359.9, 0, 0, [0, 0.6, 0, -0.6][k % 4]), "trail": (0, 0, lean + [0, 5, 0, -5][k % 4], 0, [0, 0.6, 0, -0.6][k % 4])} for k in range(4)}
    return [core, ring, trail], [
        anim("idle", 120, spin(120, 0)), anim("walk", 80, spin(80, -22)), anim("run", 48, spin(48, -46)),
        anim("attack", 24, {0: {"core": (0, 0, 0), "ring": (0, 0, 0)}, 10: {"core": (0, 0, 0, 1.5), "ring": (0, 0, 70, 1)}, 15: {"core": (0, 0, 0, -4), "ring": (0, 0, 90, -4)}, 23: {"core": (0, 0, 0), "ring": (0, 0, 0)}}, "PlayTillEnd", "Stop"),
        anim("die", 30, {0: {"core": (0, 0, 0), "ring": (0, 0, 0), "trail": (0, 0, 0)}, 29: {"core": (0, 0, 60, 0, -8.6), "ring": (0, 40, 0, 0, -10.2), "trail": (0, 0, 80, 0, -7.6)}}, "PlayTillEnd", "Hold")]


SHAPES = {"golem": golem(), "stag": stag(), "wisp": wisp()}
DEFAULT = {"golem": {"stone": STONE["earth"], "crystal": "magic:block/leycrystal/bright-earth1"}, "stag": {"hide": "magic:block/pearlwood/side", "crystal": "magic:block/leycrystal/bright-life1"},
           "wisp": {"pearl": "magic:block/leyground/aqua1", "crystal": "magic:block/leycrystal/bright-light1"}}
PALETTE = {"water": "aqua", "life": "teal", "frost": "ice", "air": "ice", "light": "amber", "shadow": "violet"}

# what: hitbox (width, height), eyes, weight, health, damage, tier, walk, run, brave
STATS = {"golem": ((0.95, 1.25), 1.1, 180, 28, 6, 2, 0.011, 0.028, True), "stag": ((0.9, 1.2), 1.15, 90, 18, 4, 1, 0.012, 0.045, False), "wisp": ((0.6, 0.9), 0.7, 5, 9, 3, 1, 0.012, 0.035, False)}


def textures(body, aspect):
    t = {"crystal": {"base": f"magic:block/leycrystal/bright-{aspect}1"}}
    if body == "golem":
        t["stone"] = {"base": STONE[aspect]}
    elif body == "stag":
        t["hide"] = {"base": "magic:block/pearlwood/side"}
    else:
        t["pearl"] = {"base": f"magic:block/leyground/{PALETTE[aspect]}1"}
    return t


def entity(body, guardian):
    (w, h), eye, weight, health, damage, tier, walk, run, brave = STATS[body]
    scale = 2.1 if guardian else 1
    aspects = [a for a, b in BODY.items() if b == body]
    code = ("leyguardian-" if guardian else "ley") + body
    size = {"x": round(w * scale, 2), "y": round(h * scale, 2)}
    physics = {"code": "controlledphysics", "stepHeight": 2.1251 if guardian else 1.1251}
    fight = [
        {"code": "magic-melee", "entityCodes": ["*"], "priority": 3, "damage": damage * (1.7 if guardian else 1), "damageTier": tier + (1 if guardian else 0), "damageType": "BluntAttack" if body == "golem" else "PiercingAttack" if body == "stag" else "Heat",
         "slot": 1, "mincooldown": 1400, "maxcooldown": 2200, "attackDurationMs": 1000, "damagePlayerAtMs": 550, "minDist": round(1.4 * scale, 1), "minVerDist": round(1.2 * scale, 1), "attackAngleRangeDeg": 35, "knockbackStrength": 1.6 if guardian else 0.6, "animation": "attack", "animationSpeed": 1},
        {"code": "magic-seek", "entityCodes": ["*"], "priority": 2.5, "movespeed": run * (1.15 if guardian else 1), "seekingRange": 32 if guardian else 18, "searchWaitMs": 1000, "executionChance": 0.6, "maxFollowTime": 40, "animation": "run", "animationSpeed": 1.2}] if guardian or brave else [
        {"code": "fleeentity", "entityCodes": ["player"], "priority": 3, "movespeed": run, "seekingRange": 16, "fleeingDistance": 24, "executionChance": 0.5, "animation": "run", "animationSpeed": 1.4, "whenInEmotionState": "fleeondamage"}]
    rest = ([{"code": "idle", "priority": 1.2, "minduration": 4000, "maxduration": 4000, "mincooldown": 15000, "maxcooldown": 60000, "animation": "graze"}] if body == "stag" and not guardian else []) + [
        {"code": "getoutofwater", "movespeed": walk, "animation": "walk"},
        {"code": "wander", "priority": 1, "movespeed": walk, "animation": "walk", "wanderChance": 0.008, "maxDistanceToSpawn": 14 if guardian else 30},
        {"code": "lookaround", "priority": 0.5}]
    boss = [{"code": "boss", "bossHpBarRange": 30}] if guardian else []
    return code, {
        "code": code, "class": "MagicCreature", "tags": ["habitat-land"], "variantgroups": [{"code": "aspect", "states": aspects}], "weight": weight * (6 if guardian else 1),
        "hitboxSize": size, "deadHitboxSize": {"x": size["x"], "y": round(size["y"] * 0.4, 2)}, "eyeHeight": round(eye * scale, 2), "knockbackResistance": 0.85 if guardian else 0.4 if body == "golem" else 0, "drops": [],
        "attributes": {"guardian": guardian, "body": body},
        "client": {"renderer": "Shape", "shape": {"base": "magic:entity/" + body}, "size": scale, "glowLevel": 40, "lightHsv": [9, 2, 9 if guardian else 5],
                   "texturesByType": {"*-" + a: textures(body, a) for a in aspects},
                   "behaviors": [{"code": "repulseagents"}, physics, {"code": "interpolateposition"}, {"code": "floatupwhenstuck", "onlyWhenDead": True}] + boss,
                   "animations": [{"code": "hurt", "animation": "attack", "animationSpeed": 2.2, "weight": 0.2, "blendMode": "Add"},
                                  {"code": "die", "animation": "die", "weight": 10, "blendMode": "Average", "triggeredBy": {"onControls": ["dead"]}},
                                  {"code": "idle", "animation": "idle", "blendMode": "Average", "triggeredBy": {"defaultAnim": True}},
                                  {"code": "walk", "animation": "walk", "blendMode": "Average"}, {"code": "run", "animation": "run", "blendMode": "Average"},
                                  {"code": "attack", "animation": "attack", "weight": 10, "blendMode": "Average"}] + ([{"code": "graze", "animation": "graze", "weight": 5, "blendMode": "Average"}] if body == "stag" else [])},
        "server": {"behaviors": [{"code": "repulseagents"}, physics, {"code": "health", "currenthealth": health, "maxhealth": health}, {"code": "deaddecay", "hoursToDecay": 0.25}, {"code": "floatupwhenstuck", "onlyWhenDead": True}] + boss + [
            {"code": "emotionstates", "states": [{"code": "aggressiveondamage" if guardian or brave else "fleeondamage", "duration": 12, "chance": 1, "slot": 0, "priority": 1, "accumType": "max"}]},
            {"code": "taskai", "aiCreatureType": "LandCreature", "aitasks": fight + rest}]},
        "sounds": {"hurt": "game:block/ceramicbreak" if body == "golem" else "game:effect/toolbreak", "death": "game:block/ceramicbreak"},
    }


def preview(file):
    """Draws every creature from the side and from the front, standing, to check the models without the game."""
    from PIL import Image, ImageDraw
    sys.path.insert(0, str(Path(__file__).parent))
    aspects = list(BODY)
    cell, scale = 260, 11
    img = Image.new("RGB", (cell * len(aspects), cell * 3), (30, 34, 46))
    draw = ImageDraw.Draw(img)

    def average(path):
        if path.startswith("game:"):
            return (62, 62, 68) if "basalt" in path else (176, 146, 104)
        im = Image.open(ROOT / "textures" / (path.split(":")[1] + ".png")).convert("RGB").resize((1, 1))
        return im.getpixel((0, 0))

    def mul(a, b):
        return [[sum(a[i][k] * b[k][j] for k in range(4)) for j in range(4)] for i in range(4)]

    def move(x, y, z):
        return [[1, 0, 0, x], [0, 1, 0, y], [0, 0, 1, z], [0, 0, 0, 1]]

    def turn(axis, deg):
        c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
        return {"X": [[1, 0, 0, 0], [0, c, -s, 0], [0, s, c, 0], [0, 0, 0, 1]], "Y": [[c, 0, s, 0], [0, 1, 0, 0], [-s, 0, c, 0], [0, 0, 0, 1]], "Z": [[c, -s, 0, 0], [s, c, 0, 0], [0, 0, 1, 0], [0, 0, 0, 1]]}[axis]

    def quads(e, m, pose, colors, out):
        o = e["rotationOrigin"]
        p = pose.get(e["name"], {})
        m = mul(m, move(*(o[i] + p.get("offset" + "XYZ"[i], 0) for i in range(3))))
        for axis in "XYZ":
            m = mul(m, turn(axis, e.get("rotation" + axis, 0) + p.get("rotation" + axis, 0)))
        m = mul(m, move(*(e["from"][i] - o[i] for i in range(3))))
        s = [b - a for a, b in zip(e["from"], e["to"])]
        c = [[sum(m[i][j] * v for j, v in enumerate((s[0] * a, s[1] * b, s[2] * d, 1))) for i in range(3)] for a in (0, 1) for b in (0, 1) for d in (0, 1)]
        col = colors[e["faces"]["north"]["texture"][1:]]
        for idx, shade in (((0, 1, 3, 2), 0.72), ((4, 5, 7, 6), 0.72), ((0, 1, 5, 4), 0.5), ((2, 3, 7, 6), 1), ((0, 2, 6, 4), 0.85), ((1, 3, 7, 5), 0.85)):
            out.append(([c[i] for i in idx], tuple(int(v * shade) for v in col)))
        for ch in e.get("children", []):
            quads(ch, m, pose, colors, out)

    for col, aspect in enumerate(aspects):
        elements, anims = SHAPES[BODY[aspect]]
        colors = {k: average(v["base"]) for k, v in textures(BODY[aspect], aspect).items()}
        views = ((-35, {}), (-90, {}), (-35, next(a for a in anims if a["code"] == "attack")["keyframes"][2]["elements"]))
        for row, (yaw, pose) in enumerate(views):
            out = []
            for e in elements:
                quads(e, move(-8, 0, -8), pose, colors, out)
            r = mul(turn("X", 14), turn("Y", yaw))
            shown = [([[sum(r[i][j] * v for j, v in enumerate((*p, 1))) for i in range(3)] for p in q], c) for q, c in out]
            shown.sort(key=lambda q: sum(p[2] for p in q[0]))
            for q, c in shown:
                draw.polygon([(cell * (col + 0.5) + p[0] * scale, cell * (row + 0.88) - p[1] * scale) for p in q], fill=c, outline=tuple(int(v * 0.8) for v in c))
    img.save(file)


for body, (elements, anims) in SHAPES.items():
    shape = {"textureWidth": 16, "textureHeight": 16, "textures": DEFAULT[body], "elements": elements, "animations": anims}
    (ROOT / "shapes" / "entity" / (body + ".json")).write_text(json.dumps(shape, indent="\t") + "\n")
    for guardian in (False, True):
        code, data = entity(body, guardian)
        (ROOT / "entities" / (code + ".json")).write_text(json.dumps(data, indent="\t") + "\n")
if len(sys.argv) > 1:
    preview(sys.argv[1])

#!/usr/bin/env python3
"""Writes the fish (entity, item, textures), the trap and weir shapes, and the names.

Run from the mod folder with VINTAGE_STORY set. The three river fish use the game's own trout, carp and pickerel
shapes by reference; their skins are painted here from those shapes' texture layout. Needs numpy and Pillow.
"""
import json
import os
import re

import numpy as np
from PIL import Image

A = "assets/riverfishing/"
VANILLA = os.path.join(os.environ["VINTAGE_STORY"], "assets/survival/shapes/entity/animal/fish/freshwater/")
PX = 4      # pixels per texture unit

FISH = {
    "grayling": dict(name="Grayling", shape="trout", climate=(-22, 6), hitbox=0.5, meat=2, size="standard-2", stack=32, health=2,
                     back=(74, 84, 98), side=(150, 160, 168), belly=(214, 214, 206), fin=(122, 62, 92), mark="spots", ink=(38, 40, 52)),
    "barbel": dict(name="Barbel", shape="carp", climate=(4, 21), hitbox=0.6, meat=4, size="standard-4", stack=16, health=4,
                   back=(88, 78, 42), side=(158, 134, 74), belly=(222, 208, 168), fin=(176, 92, 48), mark="scales", ink=(96, 76, 40)),
    "tigerfish": dict(name="Tigerfish", shape="pickerel", climate=(20, 50), hitbox=0.6, meat=4, size="long-4", stack=16, health=6,
                      back=(70, 88, 96), side=(186, 194, 192), belly=(232, 230, 220), fin=(206, 78, 34), mark="stripes", ink=(34, 38, 44)),
}


def save(path, data):
    os.makedirs(os.path.dirname(A + path), exist_ok=True)
    json.dump(data, open(A + path, "w"), indent="\t", ensure_ascii=False)


def elements(shape):
    text = re.sub(r",(\s*[}\]])", r"\1", open(VANILLA + shape + "-adult.json").read())
    data = json.loads(text)
    stack = list(data["elements"])
    while stack:
        element = stack.pop()
        yield data, element
        stack += element.get("children", [])


def cut(code, name, back, down):
    """Where a fin is see-through, so that it isn't a plain square. "back" runs towards the tail, "down" towards the belly."""
    if name == "TailFin":
        # The rear corner of the turned square, which the pickerel maps differently.
        return (np.hypot(1 - back, down) if code == "tigerfish" else np.hypot(back, down)) < 0.55
    if code == "barbel":        # a carp with one short, pointed back fin and smaller fins below
        if name in ("FinMidDorsal", "FinTearDorsal"):
            return np.ones_like(back, bool)
        if name == "DorsalFin":
            return down < 0.35 + 0.6 * back
        if name in ("FinVentral", "FinLeftMid", "FinRightMid"):
            return down > 0.7 - 0.3 * back
    return np.zeros_like(back, bool)


def paint(code, f):
    """On the body, "south" and "north" faces unwrap from belly to back, "up" is the back and "down" the belly."""
    rng = np.random.default_rng(sum(map(ord, code)))
    img = None
    order = sorted(elements(f["shape"]), key=lambda p: ("Fin" in p[1]["name"]) + 2 * ("Eye" in p[1]["name"]))
    for data, element in order:
        if img is None:
            img = np.zeros((data["textureHeight"] * PX, data["textureWidth"] * PX, 4), float)
        name = element["name"]
        for side, face in element["faces"].items():
            if face.get("enabled") is False:
                continue
            u0, v0, u1, v1 = face["uv"]
            x0, x1 = sorted((round(u0 * PX), round(u1 * PX)))
            y0, y1 = sorted((round(v0 * PX), round(v1 * PX)))
            if x1 <= x0 or y1 <= y0:
                continue
            yy, xx = np.mgrid[y0:y1, x0:x1].astype(float)
            across, along = (xx - x0 + 0.5) / (x1 - x0), (yy - y0 + 0.5) / (y1 - y0)
            colour = lambda key: np.array(f[key], float)
            if "Eye" in name:
                r = np.hypot(across - 0.5, along - 0.5)[..., None]
                rgb = np.where(r < 0.32, np.array([14, 14, 16.0]), np.array([206, 176, 84.0]))
            elif "Fin" in name:
                rays = 0.82 + 0.18 * (np.round((across + along * 0.4) * (x1 - x0)) % 2)
                rgb = colour("fin") * rays[..., None]
                if code == "grayling" and name == "DorsalFin":
                    rgb = np.where((rng.random(xx.shape) < 0.25)[..., None], np.array([70, 150, 190.0]), rgb)
            else:
                up = {"south": across, "north": 1 - across, "up": np.ones_like(across), "down": np.zeros_like(across)}.get(side, 1 - along * 0.5)
                up = up[..., None]
                rgb = np.where(up > 0.55, colour("side") + (colour("back") - colour("side")) * np.clip((up - 0.55) / 0.4, 0, 1),
                               colour("belly") + (colour("side") - colour("belly")) * np.clip(up / 0.5, 0, 1))
                flank = (up[..., 0] > 0.3) & (up[..., 0] < 1)
                if side in ("south", "north"):
                    if f["mark"] == "spots":
                        ink = flank & (up[..., 0] > 0.45) & (rng.random(xx.shape) < 0.09)
                    elif f["mark"] == "scales":
                        ink = flank & ((xx + 2 * (yy % 2)) % 4 < 1) & (yy % 2 < 1)
                    else:
                        ink = flank & (np.round((up[..., 0] - 0.3) * (x1 - x0)) % 3 == 1) & (np.floor(yy) % 7 > 0)
                    rgb = np.where(ink[..., None], rgb * 0.35 + colour("ink") * 0.65, rgb)
                rgb = rgb * (0.95 + 0.1 * rng.random(xx.shape))[..., None]
            img[y0:y1, x0:x1, :3] = rgb
            img[y0:y1, x0:x1, 3] = np.where(cut(code, name, across, along), 0, 255)
    os.makedirs(A + "textures/entity", exist_ok=True)
    Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).save(A + f"textures/entity/{code}.png")


def by_type(prefix, value, suffix="-*"):
    return {f"{prefix}-{code}{suffix}": value(f) for code, f in FISH.items()}


def entity():
    behaviors = ["repulseagents", {"code": "controlledphysics", "stepHeight": 1.1251}]
    listed = [b if isinstance(b, dict) else {"code": b} for b in behaviors]
    task = lambda code, priority, cancel, speed, anim, **extra: dict(
        {"code": code, "priority": priority, "priorityForCancel": cancel, "movespeed": speed, "animation": anim}, **extra)
    save("entities/riverfish.json", {
        "code": "riverfish", "class": "EntityFish",
        "variantgroups": [{"code": "type", "states": list(FISH)}, {"code": "age", "states": ["adult"]}],
        "hitboxSizeByType": by_type("riverfish", lambda f: {"x": f["hitbox"], "y": 0.25}),
        "deadHitboxSizeByType": by_type("riverfish", lambda f: {"x": f["hitbox"], "y": 0.25}),
        "eyeHeight": 0.2, "habitat": "Underwater",
        "drops": [{"type": "item", "code": "riverfishing:riverfishraw-{type}-{age}"}],
        "attributes": {"riverOnly": True, "handbook": {"groupcode": "creaturegroup-fish-freshwater"},
                       "baitTags": ["nobait", "bait-worm", "bait-meat", "bait-stinkmeat", "bait-stinkdough", "bait-fishtiny", "bait-fishsmall"]},
        "client": {
            "renderer": "Shape", "size": 1,
            "shapeByType": by_type("riverfish", lambda f: {"base": f"game:entity/animal/fish/freshwater/{f['shape']}-adult"}),
            "textures": {"skin": {"base": "riverfishing:entity/{type}"}},
            "behaviors": [{"code": "repulseagents"}, {"code": "controlledphysics", "stepHeight": 0}, {"code": "interpolateposition"},
                          {"code": "floatupwhenstuck", "onlyWhenDead": True}],
            "animations": [dict({"code": c, "animation": a}, **x) for c, a, x in (
                ("hurt", "hurt", {"weight": 10, "blendMode": "AddAverage"}), ("swim", "swim", {}), ("swimfast", "run", {}), ("die", "dead", {}),
                ("idle-land", "idle-land", {}), ("flop", "flopping", {}), ("idle", "idle", {"blendMode": "AddAverage", "easeOutSpeed": 4, "triggeredBy": {"defaultAnim": True}}))]},
        "server": {
            "behaviors": listed + [
                {"code": "despawn", "minPlayerDistance": 12, "belowLightLevel": 8, "minSeconds": 200},
                {"code": "health", "currenthealthByType": by_type("riverfish", lambda f: f["health"]), "maxhealthByType": by_type("riverfish", lambda f: f["health"])},
                {"code": "floatupwhenstuck", "onlyWhenDead": True},
                {"code": "emotionstates", "states": [{"code": "fleeondamage", "duration": 10, "chance": 1, "slot": 0, "priority": 1, "accumType": "max"}]},
                {"code": "taskai", "aitasks": [
                    task("fishoutofwater", 2.5, 2.6, 0.005, "flopping", animationSpeed=1.5),
                    task("fleeentity", 2, 2, 0.06, "swimfast", id="fleecreature", entityCodes=["player", "wolf-*", "fox-*", "hyena-*"], whenSwimming=True,
                         fleeDurationMs=10000, fleeingDistance=23, seekingRange=14, animationSpeed=2.3),
                    task("seekbobber", 1.8, 1.8, 0.01, "swim", id="seekbobber", entityCodes=["bobber-*"], searchType="Inanimate",
                         targetOnlyInteractableEntities=False, whenSwimming=True, seekingRange=20, animationSpeed=2),
                    task("fleeentity", -1, 2, 0.06, "swimfast", id="fleebobber", entityCodes=["bobber-*"], whenSwimming=True,
                         fleeDurationMs=10000, fleeingDistance=30, seekingRange=14, animationSpeed=2.3),
                    task("wander", 1.2, 1.35, 0.005, "swim"),
                    task("fishmovefast", 0.8, 1.5, 0.045, "swimfast"),
                    {"code": "idle", "priority": 0.9, "priorityForCancel": 1.5, "minduration": 1000, "maxduration": 6000, "mincooldown": 2000,
                     "maxcooldown": 20000, "animation": "idle"}]}],
            "spawnconditions": {
                "climate": {"minTempByType": by_type("riverfish", lambda f: f["climate"][0]), "maxTempByType": by_type("riverfish", lambda f: f["climate"][1])}}},
        "sounds": {}})


def spawning():
    """They only swim about in the rivers of River Currents; elsewhere they are caught, not seen."""
    common = {"tryOnlySurface": True, "minLightLevel": 3, "groupSize": {"dist": "verynarrowgaussian", "avg": 2, "var": 3},
              "insideBlockCodes": ["rivercurrents:riverwater-*-7", "rivercurrents:riverslow-*-7", "rivercurrents:riverpool-*-7"]}
    conditions = {"worldgen": dict(TriesPerChunk={"avg": 0.1, "var": 0}, **common),
                  "runtime": dict(group="passive", maxQuantityByGroup={"code": "riverfish-*", "maxQuantity": 6}, chance=0.0002, **common)}
    save("patches/spawn-in-rivercurrents.json", [
        {"op": "add", "path": "/server/spawnconditions/" + name, "value": value, "file": "riverfishing:entities/riverfish.json",
         "side": "server", "dependsOn": [{"modid": "rivercurrents"}]} for name, value in conditions.items()])


def item():
    grown = lambda value, young: {**by_type("riverfishraw", value, "-adult"), "*": young}
    save("itemtypes/riverfishraw.json", {
        "code": "riverfishraw",
        "variantgroups": [{"code": "type", "states": list(FISH)}, {"code": "age", "states": ["adult", "juvenile"]}],
        "shapeByType": {f"riverfishraw-{c}-{age}": {"base": f"game:entity/animal/fish/freshwater/{f['shape']}-{age}"} for c, f in FISH.items() for age in ("adult", "juvenile")},
        "textures": {"skin": {"base": "riverfishing:entity/{type}"}},
        "behaviors": [
            {"name": "GroundStorable", "properties": {"layoutByType": {"*-juvenile": "Quadrants", "*-grayling-*": "Quadrants", "*": "Halves"},
                                                      "collisionBox": {"x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.125, "z2": 1}}},
            {"name": "GroundStoredProcessable", "properties": {
                "processTime": 2,
                "processedStacksByType": {k: [{"type": "item", "code": "game:fish-raw", "quantity": {"avg": n}}] for k, n in grown(lambda f: f["meat"], 1).items()},
                "toolDurabilityCost": 1,
                "remainingItem": {"type": "item", "code": "game:bone-fish", "quantity": 1},
                "tool": "knife", "processingSound": "game:sounds/tool/groundcrafting/hidecut*", "interactionHelpCode": "groundstoredaction-flay",
                "handbookProcessIntoTitle": "groundstoredflaydesc-title", "handbookCreatedByTitle": "handbook-createdby-groundstoredflaying",
                "transferFreshness": True}}],
        "attributes": {
            "handbook": {"groupBy": ["riverfishraw-*"], "extraSections": [{"title": "riverfishing:handbook-river-title", "text": "riverfishing:handbook-river-text"}]},
            "groundStorageTransform": {"translation": {"x": 0, "y": -0.16, "z": 0}, "rotation": {"x": -90, "y": 1, "z": 30}, "origin": {"x": 0.5, "y": 0.2, "z": 0.5}},
            "inFirePitProps": {"transform": {"translation": {"x": -0.1, "y": 0.12, "z": 0}, "rotation": {"x": 0, "y": -45, "z": -90},
                                             "origin": {"x": 0.5, "y": 0.0625, "z": 0.5}, "scale": 0.95}, "useFirepitModel": "Spit"}},
        "combustiblePropsByType": {k: {"meltingPoint": 150, "meltingDuration": 90, "smeltedRatio": 1, "smeltingType": "cook",
                                       "smeltedStack": {"type": "item", "code": s}, "requiresContainer": False}
                                   for k, s in grown(lambda f: f"game:fishchunk-{f['size']}-cooked", "game:fish-cooked").items()},
        "storageFlags": 257, "materialDensity": 600,
        "maxstacksizeByType": by_type("riverfishraw", lambda f: f["stack"]),
        "creativeinventory": {"general": ["*"], "items": ["*"], "riverlife": ["*"]},
        "heldRightReadyAnimation": "holdinglanternrighthand", "heldTpIdleAnimation": "holdinglanternrighthand",
        "transitionableProps": [{"type": "Perish", "freshHours": {"avg": 36}, "transitionHours": {"avg": 24},
                                 "transitionedStack": {"type": "item", "code": "game:rot"}, "transitionRatio": 1}],
        "guiTransform": {"rotation": {"x": 63, "y": 2, "z": -117}, "origin": {"x": 0.5, "y": 0.12, "z": 0.5}, "scale": 2.4},
        "groundTransform": {"rotation": {"x": -90, "y": 0, "z": 0}, "origin": {"x": 0.5, "y": 0.1, "z": 0.5}, "scale": 3},
        "tpHandTransform": {"translation": {"x": -0.9, "y": -0.2, "z": -0.6}, "rotation": {"x": 0, "y": 0, "z": 90},
                            "origin": {"x": 0.5, "y": 0.1, "z": 0.5}, "scale": 0.8}})


def box(name, a, b, tex, **extra):
    size = [b[i] - a[i] for i in range(3)]
    faces = {side: {"texture": "#" + tex, "uv": [0, 0, min(16, size[u]), min(16, size[v])]}
             for side, (u, v) in {"north": (0, 1), "south": (0, 1), "east": (2, 1), "west": (2, 1), "up": (0, 2), "down": (0, 2)}.items()}
    return {"name": name, "from": a, "to": b, "rotationOrigin": [8, 8, 8], "faces": faces, **extra}


def shapes():
    head = {"textureWidth": 16, "textureHeight": 16, "textures": {"wicker": "riverfishing:block/wicker", "stake": "game:block/wood/debarked/oak"}}
    # The basket lies along north-south. Its mouth is at the south end, its closed end points north.
    e = []
    for i, (z0, z1, lo, hi) in enumerate(((9, 16, 2, 14), (4, 9, 3, 13), (0, 4, 5, 11))):
        h = hi - lo
        e += [box(f"floor{i}", [lo + 1, 0.5, z0], [hi - 1, 1.5, z1], "wicker"), box(f"top{i}", [lo + 1, h - 1, z0], [hi - 1, h, z1], "wicker"),
              box(f"left{i}", [lo, 1.5, z0], [lo + 1, h - 1, z1], "wicker"), box(f"right{i}", [hi - 1, 1.5, z0], [hi, h - 1, z1], "wicker")]
    e.append(box("end", [6, 1.5, 0], [10, 5, 0.8], "wicker"))
    for i, z in enumerate((15.5, 8.7)):
        r = 0.6
        e += [box(f"hoopT{i}", [2.5, 11.6 - i * 2, z - r], [13.5, 12.5 - i * 2, z], "stake"), box(f"hoopL{i}", [1.6 + i, 1, z - r], [2.4 + i, 11.6 - i * 2, z], "stake"),
              box(f"hoopR{i}", [13.6 - i, 1, z - r], [14.4 - i, 11.6 - i * 2, z], "stake")]
    for name, a, b, axis, turn in (("funnelL", [3.5, 1.5, 10], [4, 11, 16], "rotationY", -25), ("funnelR", [12, 1.5, 10], [12.5, 11, 16], "rotationY", 25)):
        flap = box(name, a, b, "wicker")
        flap.update({"rotationOrigin": [a[0], 6, 16], axis: turn})
        e.append(flap)
    save("shapes/block/fishtrap.json", dict(head, elements=e))

    # Stakes with wattle woven between them, running west to east.
    e = [box(f"stake{i}", [x, 0, 7 + (i % 2) * 0.6], [x + 1.3, 16, 8.3 + (i % 2) * 0.6], "stake") for i, x in enumerate((0.8, 4.6, 8.4, 12.2))]
    e += [box(f"wattle{i}", [0, y, 7.4], [16, y + 3.4, 8.4], "wicker") for i, y in enumerate((0.3, 4.2, 8.1, 12))]
    save("shapes/block/weir.json", dict(head, elements=e))


def wicker():
    rng = np.random.default_rng(7)
    y, x = np.mgrid[0:32, 0:32]
    over = ((x // 4 + y // 4) % 2 == 0)
    level = np.where(over, 0.72 + 0.28 * np.sin((x % 4 + 0.5) / 4 * np.pi), 0.5 + 0.2 * np.sin((y % 4 + 0.5) / 4 * np.pi))
    level = level * np.where(y % 4 == 3, 0.75, 1) * (0.92 + 0.16 * rng.random((32, 32)))
    rgb = np.array([172, 132, 78])[None, None] * level[..., None]
    os.makedirs(A + "textures/block", exist_ok=True)
    Image.fromarray(np.dstack([np.clip(rgb, 0, 255), np.full((32, 32), 255)]).astype(np.uint8)).save(A + "textures/block/wicker.png")


def blocks():
    common = {
        "blockmaterial": "Wood", "drawtype": "json", "faceCullMode": "NeverCull", "lightAbsorption": 0, "replaceable": 100, "resistance": 1.5,
        "sidesolid": {"all": False}, "sideopaque": {"all": False}, "emitSideAo": {"all": False},
        "sounds": {"place": "game:block/planks", "break": "game:block/planks", "hit": "game:block/planks", "walk": "game:walk/wood"},
        "combustibleProps": {"burnTemperature": 600, "burnDuration": 12}}
    book = [{"title": "riverfishing:handbook-trap-title", "text": "riverfishing:handbook-trap-text"}]
    save("blocktypes/fishtrap.json", dict(common, **{
        "code": "fishtrap", "class": "RiverFishing.BlockFishTrap", "entityClass": "RiverFishing.FishTrap", "maxStackSize": 8,
        "variantgroups": [{"code": "side", "loadFromProperties": "game:abstract/horizontalorientation"}],
        "creativeinventory": {"general": ["*-north"], "riverlife": ["*-north"]},
        "attributes": {"handbook": {"groupBy": ["fishtrap-*"], "extraSections": book}},
        "shapeByType": {f"*-{side}": {"base": "riverfishing:block/fishtrap", "rotateY": turn} for side, turn in (("north", 0), ("east", 270), ("south", 180), ("west", 90))},
        "drops": [{"type": "block", "code": "riverfishing:fishtrap-north"}],
        "collisionselectionbox": {"x1": 0.1, "y1": 0, "z1": 0.1, "x2": 0.9, "y2": 0.75, "z2": 0.9}}))
    save("blocktypes/weir.json", dict(common, **{
        "code": "weir", "class": "RiverFishing.BlockWeir", "maxStackSize": 64,
        "variantgroups": [{"code": "across", "states": ["we", "ns"]}],
        "creativeinventory": {"general": ["*-we"], "riverlife": ["*-we"]},
        "attributes": {"handbook": {"groupBy": ["weir-*"], "extraSections": book}},
        "shapeByType": {"*-we": {"base": "riverfishing:block/weir"}, "*-ns": {"base": "riverfishing:block/weir", "rotateY": 90}},
        "drops": [{"type": "block", "code": "riverfishing:weir-we"}],
        "collisionselectionboxByType": {"*-we": {"x1": 0, "y1": 0, "z1": 0.42, "x2": 1, "y2": 1, "z2": 0.56},
                                        "*-ns": {"x1": 0.42, "y1": 0, "z1": 0, "x2": 0.56, "y2": 1, "z2": 1}}}))
    stick, rope = {"type": "item", "code": "game:stick"}, {"type": "item", "code": "game:rope"}
    traps = [{"ingredientPattern": "TST,TRT,TST", "ingredients": {"T": {"type": "item", "code": "game:" + reed, "quantity": 2}, "S": stick, "R": rope},
              "width": 3, "height": 3, "output": {"type": "block", "code": "riverfishing:fishtrap-north"}} for reed in ("cattailtops", "papyrustops")]
    save("recipes/grid/fishtrap.json", traps)
    save("recipes/grid/weir.json", {"ingredientPattern": "SSS,SSS", "ingredients": {"S": stick}, "width": 3, "height": 2,
                                    "output": {"type": "block", "code": "riverfishing:weir-we", "quantity": 2}})


def lang():
    names = {"game:tabname-riverlife": "River Life"}
    for code, f in FISH.items():
        names[f"item-creature-riverfish-{code}-adult"] = f["name"]
        names[f"item-riverfishraw-{code}-adult"] = f"{f['name']} (raw)"
        names[f"item-riverfishraw-{code}-juvenile"] = f"Young {f['name'].lower()} (raw)"
    names.update({
        "itemdesc-riverfishraw-grayling-*": "Lives in cold rivers.",
        "itemdesc-riverfishraw-barbel-*": "Lives in temperate rivers, near the bottom.",
        "itemdesc-riverfishraw-tigerfish-*": "Lives in hot rivers.",
        "block-fishtrap-*": "Fish trap", "block-weir-*": "Stake weir",
        "blockdesc-fishtrap-*": "Stand it in water. It fills by itself and the fish keep.",
        "blockdesc-weir-*": "Join panels to a fish trap in a river to lead more fish into it.",
        "blockhelp-trap-empty": "Take the fish",
        "trap-nowater": "Needs open water",
        "trap-rate": "About {0} fish a day",
        "trap-weir": "{0} weir panels",
        "trap-crowd": "Shares its fish with other traps nearby",
        "spot-pool": "Pool below rapids", "spot-mouth": "River mouth", "spot-shelter": "Sheltered behind a rock", "spot-deep": "Deep water",
        "run-salmon": "The salmon are running", "run-shad": "The shad are running",
        "hint-pool": "Fish rest in the calm water below rapids. This is a good spot.",
        "hint-mouth": "The river brings food out into open water here. This is a good spot.",
        "hint-shelter": "Fish shelter from the current behind rocks. This is a good spot.",
        "hint-deep": "The river is deep here, and fish like that.",
        "hint-run-salmon": "The salmon are running! In autumn they swim up cold rivers.",
        "hint-run-shad": "The shad are running! In spring they swim up mild rivers.",
        "handbook-river-title": "River fish",
        "handbook-river-text": "Grayling live in cold rivers, barbel in temperate ones and tigerfish in hot ones. They only bite where the water runs.<br><br><strong>Good spots</strong><br>Fish rest where they needn't fight the current: in calm pools below rapids, behind rocks with the river running past on both sides, in deep water, and at river mouths.<br><br><strong>Runs</strong><br>In autumn salmon swim up cold rivers, and in spring shad swim up mild ones. For that season they are most of what bites, and they bite much sooner.",
        "handbook-trap-title": "Traps and weirs",
        "handbook-trap-text": "A fish trap in a river catches about one fish a day, half that in still water. Good spots and runs count for traps too. It stops at four fish and they keep fresh in the water, so there is no hurry to come back.<br><br>Join stake weir panels to the trap, side by side on the same level. Each adds a tenth, up to eight panels. Traps close together share the same fish. Pike and other big fish don't fit in."})
    save("lang/en.json", names)


for code, f in FISH.items():
    paint(code, f)
wicker()
entity()
spawning()
item()
shapes()
blocks()
lang()
save("config/fishruns/salmon.json", {"code": "salmon", "fish": "game:fish-freshwater-salmon-coho-adult", "season": "Fall", "maxTemp": 8})
save("config/fishruns/shad.json", {"code": "shad", "fish": "game:fish-freshwater-alewife-shad-adult", "season": "Spring", "minTemp": 3, "maxTemp": 20})

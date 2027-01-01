#!/usr/bin/env python3
"""Writes the barge: entity, item, recipe, shape and names. Run from the mod folder."""
import json

WOODS = {"birch": "Birch", "oak": "Oak", "maple": "Maple", "pine": "Pine", "acacia": "Acacia", "kapok": "Kapok",
         "baldcypress": "Bald cypress", "larch": "Larch", "redwood": "Redwood", "ebony": "Ebony", "walnut": "Walnut",
         "purpleheart": "Purpleheart"}
A = "assets/rivertravel/"
STORE = [(f"{side} hold {row + 1}", f"{side[0]}Hold{row + 1}", [x, 3, z])
         for side, z in (("Left", 8), ("Right", -8)) for row, x in enumerate((-24, -8, 8))]


def save(path, data):
    json.dump(data, open(A + path, "w"), indent="\t", ensure_ascii=False)


def box(name, a, b, tex, **extra):
    faces = {}
    for side, (u, v) in {"north": (0, 1), "south": (0, 1), "east": (2, 1), "west": (2, 1), "up": (0, 2), "down": (0, 2)}.items():
        faces[side] = {"texture": "#" + tex, "uv": [0, 0, min(16, b[u] - a[u]), min(16, b[v] - a[v])]}
    return {"name": name, "from": a, "to": b, "rotationOrigin": a, "faces": faces, **extra}


def split(name, a, b, tex):
    """Long planks in pieces of 16, because a texture is 16 wide."""
    out, x, n = [], a[0], 0
    while x < b[0]:
        end = min(x + 16, b[0])
        out.append(box(f"{name}{n}", [x, a[1], a[2]], [end, b[1], b[2]], tex))
        x, n = end, n + 1
    return out


def anchor(name, code, a, size, extra=None):
    point = {"code": code, "posX": str(size[0] / 2), "posY": "0.0", "posZ": str(size[2] / 2),
             "rotationX": "0.0", "rotationY": "0.0", "rotationZ": "0.0"}
    return {"name": name, "from": a, "to": [a[i] + size[i] for i in range(3)], "rotationOrigin": a, "faces": {},
            "attachmentpoints": [point]}


def shape():
    # The bow points to -x. Five blocks long and a bit over two wide, centred on 8, 8.
    e = []
    for i, z in enumerate(range(-9, 25, 6)):
        e += split(f"floor{i}_", [-28, 0, z], [44, 3, min(z + 6, 25)], "planks")
    for name, z in (("left", 25), ("right", -10)):
        e += split(name + "Low", [-28, 0, z], [44, 4, z + 1], "beam")
        e += split(name + "High", [-30, 4, z - 0.2], [46, 8, z + 1.2], "beam")
    for name, x, turn in (("bow", -28, 40), ("stern", 44, -40)):
        for i, z in enumerate((-9, 2.3, 13.6)):
            plank = box(f"{name}{i}", [x - 1.5, 0, z], [x + 1.5, 11, z + 11.4], "planks")
            plank.update({"rotationOrigin": [x, 0, 8], "rotationZ": turn})
            e.append(plank)
        e.append(box(name + "Rail", [x - (8 if x < 0 else -5), 7, -10], [x + (-5 if x < 0 else 8), 9.5, 26], "beam"))
    for i, x in enumerate((-25, 24.5)):
        e.append(box(f"rib{i}", [x, 3, -9], [x + 1, 5, 25], "beam"))
    e.append(box("bench", [36, 3, 0], [42, 7, 16], "planks"))
    e += [anchor(name, code + "AP", at, (16, 16, 16)) for _, code, at in STORE for name in (code,)]
    e.append(anchor("HelmSeat", "HelmAP", [30, 7, 0], (16, 7, 16)))
    e.append(anchor("OarStorage", "OarAP", [-24, 8, -13], (64, 3, 3)))
    root = {"name": "origin", "from": [0, 0, 0], "to": [0, 0, 0], "rotationOrigin": [8, 0, 8], "faces": {}, "children": e}
    save("shapes/entity/barge.json", {
        "textureWidth": 16, "textureHeight": 16,
        "textures": {"planks": "game:block/wood/planks/oak1", "beam": "game:block/wood/debarked/oak"},
        "elements": [root],
        "animations": [lean("turnLeft", 4), lean("turnRight", -4)]})


def lean(code, degrees):
    return {"name": code, "code": code.lower(), "quantityframes": 3, "onActivityStopped": "EaseOut", "onAnimationEnd": "Hold",
            "keyframes": [{"frame": 0, "elements": {}}, {"frame": 2, "elements": {"origin": {"rotationX": degrees, "rotationY": 0, "rotationZ": 0}}}]}


TEXTURES = {"planks": {"base": "game:block/wood/planks/{material}1"}, "beam": {"base": "game:block/wood/debarked/{material}"}}


def entity():
    slots = [{"code": label, "forCategoryCodes": ["seat", "chest", "ropetiepost", "basket", "crate"],
              "attachmentPointCode": code + "AP", "stepParentTo": {"": {"elementName": code}}} for label, code, _ in STORE]
    slots.append({"code": "Helm", "forCategoryCodes": []})
    slots.append({"code": "Oar Storage", "forCategoryCodes": ["oar"], "attachmentPointCode": "OarAP",
                  "stepParentTo": {"": {"elementName": "OarStorage"}}})
    common = ["repulseagents", "passivephysicsmultibox"]
    save("entities/barge.json", {
        "code": "barge", "class": "EntityBoat", "tags": ["inanimate", "vehicle"], "weight": 900,
        "variantgroups": [{"code": "material", "states": list(WOODS)}],
        "attributes": {
            "deconstructible": True,
            "deconstructDrops": [
                {"type": "item", "code": "game:plank-{material}", "quantity": 36},
                {"type": "block", "code": "game:supportbeam-{material}", "quantity": 3},
                {"type": "item", "code": "game:rope", "quantity": 3}],
            "shouldSwivelFromMotion": False, "speedMultiplier": 0.6, "swimmingOffsetY": 0.45,
            "requiresPaddlingTool": True, "rightClickPickup": True,
            "riverTravel": {"rapidsWear": 0.25, "flipChance": 0},
            "mountAnimations": {"idle": "sitflooridle", "ready": "crudeOarReady", "forwards": "crudeOarForward", "backwards": "crudeOarBackward"}},
        "hitboxSize": {"x": 2, "y": 0.6, "z": 2},
        "behaviorConfigs": {
            "passivephysicsmultibox": {
                "collisionBoxes": [{"x1": -1.1, "y1": 0, "z1": z, "x2": 1.1, "y2": 0.6, "z2": z + 1.6} for z in (-2.4, -0.8, 0.8)],
                "groundDragFactor": 1, "airDragFallingFactor": 0.5, "gravityFactor": 1.0},
            "creaturecarrier": {"seats": [{"apName": "HelmAP", "controllable": True, "bodyYawLimit": None, "eyeHeight": 1}]},
            "rideableaccessories": {"dropContentsOnDeath": True, "wearableSlots": slots},
            # The same order as the slots, or chest contents end up in the wrong hold.
            "selectionboxes": {"selectionBoxes": [code + "AP" for _, code, _ in STORE] + ["HelmAP", "OarAP"]}},
        "client": {
            "size": 1, "renderer": "Shape", "shape": {"base": "rivertravel:entity/barge"}, "textures": TEXTURES,
            "animations": [{"code": c, "animation": c, "animationSpeed": 1, "easeInSpeed": 2, "easeOutSpeed": 2} for c in ("turnLeft", "turnRight")],
            "behaviors": [{"code": c} for c in common + ["interpolateposition", "selectionboxes", "rideableaccessories", "creaturecarrier"]]},
        "server": {"behaviors": [{"code": c} for c in common + ["selectionboxes", "rideableaccessories", "creaturecarrier"]]},
        "sounds": {}})


def item():
    save("itemtypes/barge.json", {
        "code": "barge", "class": "ItemBoat", "variantgroups": [{"code": "material", "states": list(WOODS)}],
        "shape": {"base": "rivertravel:entity/barge"}, "textures": TEXTURES,
        "attributes": {"handbook": {"groupBy": ["barge-*"], "extraSections": [
            {"title": "rivertravel:handbook-travel-title", "text": "rivertravel:handbook-travel-text"}]}},
        "heldTpIdleAnimation": "holdunderarm", "maxstacksize": 1, "materialDensity": 1, "liquidSelectable": 1,
        "creativeinventory": {"general": ["*"], "items": ["*"], "riverlife": ["*"]},
        "guiTransform": {"translation": {"x": 4, "y": 7, "z": 0}, "rotation": {"x": -32, "y": -35, "z": -180},
                         "origin": {"x": 0.5, "y": 0, "z": 0.5}, "scale": 0.5},
        "groundTransform": {"translation": {"x": 0, "y": 0, "z": 0}, "rotation": {"x": 0, "y": 0, "z": 0},
                            "origin": {"x": 0.5, "y": 0, "z": 0.5}, "scale": 3},
        "tpHandTransform": {"translation": {"x": -0.73, "y": 0.54, "z": -0.5}, "rotation": {"x": -85, "y": -34, "z": 0},
                            "origin": {"x": 0.5, "y": 0, "z": 0.5}, "scale": 0.45}})
    save("recipes/grid/barge.json", {
        "ingredientPattern": "PPP,BRB,PPP",
        "ingredients": {
            "P": {"type": "item", "code": "game:plank-*", "name": "wood", "quantity": 6, "allowedVariants": list(WOODS)},
            "B": {"type": "block", "code": "game:supportbeam-*", "quantity": 2},
            "R": {"type": "item", "code": "game:rope", "quantity": 4}},
        "width": 3, "height": 3, "output": {"type": "item", "code": "rivertravel:barge-{wood}"}})


def lang():
    names = {"game:tabname-riverlife": "River Life"}
    for code, name in WOODS.items():
        names[f"item-barge-{code}"] = names[f"item-creature-barge-{code}"] = name + " barge"
    names.update({
        "itemdesc-barge-*": "Slow, flat and steady, with room for six chests. Needs an oar.",
        "hull-info": "Hull: {0}%. Lift it out of the water to mend it",
        "hull-60": "The lashings are working loose.",
        "hull-30": "The boat is taking a beating. Get out of the rapids!",
        "hull-10": "The boat is about to break up!",
        "tipped": "The rapids tipped you out.",
        "broken": "The rapids broke the boat apart.",
        "handbook-travel-title": "Travelling by river",
        "handbook-travel-text": "The current carries any boat with someone in it. Going downstream is faster, going upstream slower. An empty boat stays where you leave it.<br><br><strong>Rapids</strong><br>Rapids shake a raft apart, faster if it scrapes along the bank, and can tip you out. A barge is tougher and does not tip. Lifting a boat out of the water (sneak and right-click while it is empty) and setting it down again mends it, so carry it round the worst stretches, or dig a canal.<br><br><strong>Barges</strong><br>A barge has six places for chests, crates, baskets or seats and one for the oar. It is slow, but the river does most of the work."})
    save("lang/en.json", names)


shape()
entity()
item()
lang()

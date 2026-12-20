"""Generate a placeholder 5m water wheel shape from the vanilla 3m shape.

Scales every element under MainOrigin by 5/3 in the wheel's plane (Y and Z),
keeping X (the axle direction) unchanged so the wheel stays one block wide.
Element names, and therefore the construction-stage groups
(MainOrigin/ORIGIN1WoodShaft ... ORIGIN7Paddles), are kept as they are.

This is a stand-in until a proper 5m model is made in VS Model Creator.

Usage:
  python tools/gen_waterwheel5m.py <game>/assets/survival/shapes/block/wood/mechanics/waterwheel3m.json \
      mods/waterwheeloverhaul/assets/waterwheeloverhaul/shapes/block/waterwheel5m.json
"""
import json
import sys

SCALE = 5 / 3


def scale_vec(v):
    return [v[0], round(v[1] * SCALE, 4), round(v[2] * SCALE, 4)]


def scale_tree(elements):
    for el in elements:
        for key in ("from", "to", "rotationOrigin"):
            if key in el:
                el[key] = scale_vec(el[key])
        scale_tree(el.get("children", []))


def main(src, dst):
    with open(src, encoding="utf-8") as f:
        shape = json.load(f)
    shape.pop("editor", None)
    for root in shape["elements"]:
        if root["name"] != "MainOrigin":
            raise SystemExit("unexpected root element " + root["name"])
        # Keep MainOrigin at the block centre; scale everything below it.
        scale_tree(root.get("children", []))
    with open(dst, "w", encoding="utf-8") as f:
        json.dump(shape, f, separators=(",", ":"))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])

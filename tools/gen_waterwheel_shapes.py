"""Generate Water Wheel Overhaul shapes from the vanilla 3m water wheel shape.

Outputs (into the mod's shapes/block folder):
  waterwheel3m-bronze.json  Vanilla geometry, metal texture set to tin bronze.
                            It needs its own file because the mechanical power
                            renderer caches one mesh per shape path and rotation
                            (MechNetworkRenderer.AddDevice), not per block. If the
                            bronze wheel used the vanilla path it would be drawn
                            with whichever wheel's textures loaded first (iron).
  waterwheel5m.json         Placeholder 5m wheel: everything under MainOrigin is
                            scaled by 5/3 in the wheel plane (Y and Z); X (the
                            axle) is unchanged so the wheel stays one block wide.
  waterwheel5m-collision.json  The game's 3m collision shape (1.23 and later),
                            scaled the same way.

Element names, and so the construction-stage groups
(MainOrigin/ORIGIN1WoodShaft ... ORIGIN7Paddles), are kept as they are.

Usage:
  python tools/gen_waterwheel_shapes.py <game>/assets/survival/shapes/block/wood/mechanics/waterwheel3m.json \
      mods/WaterWheelOverhaul/assets/waterwheeloverhaul/shapes/block
"""
import copy
import json
import os
import sys

SCALE_5M = 5 / 3
BRONZE_METAL = "game:block/metal/sheet-plain/tinbronze2"


def scale_tree(elements, k):
    for el in elements:
        for key in ("from", "to", "rotationOrigin"):
            if key in el:
                v = el[key]
                el[key] = [v[0], round(v[1] * k, 4), round(v[2] * k, 4)]
        scale_tree(el.get("children", []), k)


def write(shape, path):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(shape, f, separators=(",", ":"))


def main(src, outdir):
    with open(src, encoding="utf-8-sig") as f:
        shape = json.load(f)
    shape.pop("editor", None)
    # Texture paths without a domain would resolve to this mod's domain once the
    # shape lives here, so point them back at the game's textures.
    for key, path in shape.get("textures", {}).items():
        if ":" not in path:
            shape["textures"][key] = "game:" + path
    roots = [el["name"] for el in shape["elements"]]
    if roots != ["MainOrigin"]:
        raise SystemExit("unexpected root elements: %s" % roots)

    bronze = copy.deepcopy(shape)
    for key in ("metal", "hub"):
        bronze["textures"][key] = BRONZE_METAL
    write(bronze, os.path.join(outdir, "waterwheel3m-bronze.json"))

    big = copy.deepcopy(shape)
    scale_tree(big["elements"][0].get("children", []), SCALE_5M)
    write(big, os.path.join(outdir, "waterwheel5m.json"))

    with open(src.replace(".json", "-collision.json"), encoding="utf-8-sig") as f:
        collision = json.load(f)
    scale_tree(collision["elements"][0].get("children", []), SCALE_5M)
    write(collision, os.path.join(outdir, "waterwheel5m-collision.json"))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])

"""Writes assets/craftingbench/shapes/block/bench.json. North variant: the wall is at z=0, the player stands at z=16, the right half lies towards +x."""
import json, pathlib

TEXTURES = {
    "surface": "game:block/wood/workbench/top",
    "top": "game:block/wood/table/normal/top",
    "wood": "game:block/wood/debarked/oak",
    "dark": "game:block/wood/debarked/walnut",
    "board": "game:block/wood/planks/oak1",
    "iron": "game:block/metal/tarnished/rusty-iron",
}


def box(name, start, end, texture, up=None, skip=()):
    size = [e - s for s, e in zip(start, end)]
    # (width, height) seen on each face. Long pieces turn the texture so the grain runs along them.
    spans = {"north": (size[0], size[1]), "south": (size[0], size[1]), "east": (size[2], size[1]), "west": (size[2], size[1]),
             "up": (size[0], size[2]), "down": (size[0], size[2])}
    faces = {}
    for i, (side, (w, h)) in enumerate(spans.items()):
        if side in skip:
            continue
        tall = h > w
        across, along = (h, w) if tall else (w, h)
        across = min(across, 16)
        offset = (i * 5 + sum(map(ord, name))) % 16
        offset = min(offset, 16 - min(along, 16))
        face = {"texture": "#" + texture, "uv": [0, offset, across, offset + min(along, 16)]}
        if tall:
            face["rotation"] = 90
        faces[side] = face
    if up:
        faces["up"] = {"texture": "#" + up, "uv": [0, 0, 16, 16]}
    return {"name": name, "from": start, "to": end, "faces": faces}


parts = [
    # Work surface: the marked half on the left, plain boards on the right
    box("SurfaceLeft", [0, 13, 0], [16, 16, 16], "wood", up="surface", skip=("east",)),
    box("SurfaceRight", [16, 13, 0], [32, 16, 16], "wood", up="top", skip=("west",)),
    # Apron and legs
    box("ApronFrontLeft", [3.5, 10.5, 13.5], [16, 13, 14.5], "dark", skip=("up",)),
    box("ApronFrontRight", [16, 10.5, 13.5], [28.5, 13, 14.5], "dark", skip=("up",)),
    box("ApronBackLeft", [3.5, 10.5, 1.5], [16, 13, 2.5], "dark", skip=("up",)),
    box("ApronBackRight", [16, 10.5, 1.5], [28.5, 13, 2.5], "dark", skip=("up",)),
]
for x, side in ((0.5, "Left"), (28.5, "Right")):
    for z, depth in ((0.5, "Back"), (12.5, "Front")):
        parts.append(box(f"Leg{side}{depth}", [x, 0, z], [x + 3, 13, z + 3], "wood", skip=("up",)))
    parts.append(box(f"Stretcher{side}", [x + 0.75, 2.5, 3.5], [x + 2.25, 4.5, 12.5], "dark"))
# Lower shelf with some boards on it
parts += [
    box("ShelfLeft", [1.25, 4.5, 2], [16, 5.5, 14], "board"),
    box("ShelfRight", [16, 4.5, 2], [30.75, 5.5, 14], "board"),
    box("StockA", [4, 5.5, 4], [18, 6.5, 7], "wood"),
    box("StockB", [5, 5.5, 7.5], [19, 6.5, 10.5], "dark"),
    box("StockC", [6, 6.5, 5.5], [20, 7.5, 8.5], "wood"),
    # Front vise on the right
    box("ViseJaw", [21, 9.5, 16.5], [28, 15.5, 18], "dark"),
    box("ViseScrew", [24, 11, 14.5], [25, 12, 19.5], "iron"),
    box("ViseHandle", [24.25, 8.75, 18.75], [24.75, 14.25, 19.25], "iron"),
]
# Tool wall: posts, boards, and a rail with pegs under each row of tools
for i, (start, end) in enumerate(((16, 20.9), (21.1, 26.4), (26.6, 31.5))):
    parts.append(box(f"Board{i}Left", [1, start, 0], [16, end, 0.5], "board"))
    parts.append(box(f"Board{i}Right", [16, start, 0], [31, end, 0.5], "board"))
for x, name in ((0, "Left"), (15.25, "Middle"), (30.5, "Right")):
    parts.append(box("Post" + name, [x, 16, 0], [x + 1.5, 32, 1], "dark"))
parts.append(box("RailTopLeft", [0, 31, 0], [16, 32, 1.5], "dark"))
parts.append(box("RailTopRight", [16, 31, 0], [32, 32, 1.5], "dark"))

out = pathlib.Path(__file__).parent.parent / "assets/craftingbench/shapes/block/bench.json"
out.write_text(json.dumps({"textureWidth": 16, "textureHeight": 16, "textures": TEXTURES, "elements": parts}, indent=1) + "\n")
print(len(parts), "elements")

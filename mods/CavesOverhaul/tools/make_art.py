#!/usr/bin/env python3
"""Draws the mod's textures and writes its block shapes. All art here is original.
Run from the mod folder: python3 tools/make_art.py (needs Pillow)."""
import json, random
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent / "assets" / "cavesoverhaul"
S = 32


def shade(c, d):
    return tuple(max(0, min(255, int(v + d))) for v in c)


def mix(a, b, t):
    return tuple(x + (y - x) * t for x, y in zip(a, b))


def save(img, name):
    p = ROOT / "textures" / "block" / (name + ".png")
    p.parent.mkdir(parents=True, exist_ok=True)
    img.save(p)


def cap(seed, mid, rim, spot, spots):
    """A cap from above: lighter in the middle, darker rim, a few spots."""
    rng = random.Random(seed)
    img = Image.new("RGB", (S, S))
    for y in range(S):
        for x in range(S):
            d = max(abs(x - 15.5), abs(y - 15.5)) / 16
            img.putpixel((x, y), shade(mix(mid, rim, d * d), rng.randint(-8, 8)))
    for _ in range(spots):
        x, y = rng.randrange(2, S - 3), rng.randrange(2, S - 3)
        for dx, dy in ((0, 0), (1, 0), (0, 1), (1, 1)):
            img.putpixel((x + dx, y + dy), shade(spot, rng.randint(-10, 10)))
    return img


def stem(seed, top, foot):
    """Upright fibres, darker toward the foot."""
    rng = random.Random(seed)
    img = Image.new("RGB", (S, S))
    lines = [rng.randint(-14, 14) for _ in range(S)]
    for y in range(S):
        for x in range(S):
            img.putpixel((x, y), shade(mix(top, foot, y / S), lines[x] + rng.randint(-4, 4)))
    return img


def pearl():
    rng = random.Random(5)
    img = Image.new("RGB", (S, S))
    for y in range(S):
        for x in range(S):
            d = ((x % 16 - 5) ** 2 + (y % 16 - 5) ** 2) ** 0.5 / 14
            img.putpixel((x, y), shade(mix((244, 238, 224), (190, 176, 150), min(1, d)), rng.randint(-5, 5)))
    return img


def box(name, x, y, z, w, h, d, tex, scale=2):
    """A box whose sides take as much of the 32 px texture as they are long."""
    def face(u, v):
        return {"texture": "#" + tex, "uv": [0, 0, min(16, u * scale), min(16, v * scale)]}
    return {
        "name": name, "from": [x, y, z], "to": [x + w, y + h, z + d],
        "faces": {"north": face(w, h), "south": face(w, h), "east": face(d, h), "west": face(d, h),
                  "up": face(16, 16) if tex == "cap" else face(w, d), "down": face(w, d)}
    }


def shape(name, elements):
    p = ROOT / "shapes" / "block" / (name + ".json")
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(json.dumps({"textureWidth": 16, "textureHeight": 16, "elements": elements}, indent=1) + "\n")


def mushrooms(kind, seed, count, tall, wide, thick):
    for n in range(1, 4):
        rng = random.Random(seed * 10 + n)
        parts, placed, tries = [], [], 0
        while len(placed) < count + n - 2 and tries < 200:
            tries += 1
            w = round(rng.uniform(*wide), 1)
            x, z = rng.uniform(2, 14 - w), rng.uniform(2, 14 - w)
            if any(abs(x + w / 2 - a) < (w + b) / 2 and abs(z + w / 2 - c) < (w + b) / 2 for a, c, b in placed):
                continue
            placed.append((x + w / 2, z + w / 2, w))
            h, t = round(rng.uniform(*tall), 1), round(w * thick, 1)
            s = max(0.7, round(w * 0.28, 1))
            x, z, i = round(x, 1), round(z, 1), len(placed)
            parts.append(box(f"stem{i}", round(x + (w - s) / 2, 2), 0, round(z + (w - s) / 2, 2), s, h, s, "stem"))
            parts.append(box(f"cap{i}", x, h, z, w, t, w, "cap"))
            inset = round(w * 0.2, 2)
            parts.append(box(f"crown{i}", round(x + inset, 2), round(h + t, 2), round(z + inset, 2), round(w - 2 * inset, 2), round(t * 0.6, 2), round(w - 2 * inset, 2), "cap"))
        shape(f"cavefungus/{kind}{n}", parts)


def pearls():
    for n in range(1, 4):
        rng = random.Random(70 + n)
        parts = []
        for i in range(5 + n):
            w = round(rng.uniform(0.9, 1.9), 1)
            x, z = round(rng.uniform(4, 12 - w), 1), round(rng.uniform(4, 12 - w), 1)
            # Rounded: a flat, wide box crossed by a narrow, tall one.
            e = round(w * 0.2, 2)
            parts.append(box(f"pearl{i}a", x, e, z, w, round(w - 2 * e, 2), w, "pearl"))
            parts.append(box(f"pearl{i}b", round(x + e, 2), 0, round(z + e, 2), round(w - 2 * e, 2), w, round(w - 2 * e, 2), "pearl"))
        shape(f"cavepearls{n}", parts)


save(cap(1, (232, 224, 206), (196, 182, 156), (246, 242, 230), 7), "cavefungus/palecap-cap")
save(stem(2, (236, 230, 216), (188, 176, 154)), "cavefungus/palecap-stem")
save(cap(3, (176, 92, 48), (112, 52, 30), (214, 142, 84), 5), "cavefungus/rustcap-cap")
save(stem(4, (190, 150, 112), (120, 84, 60)), "cavefungus/rustcap-stem")
save(cap(6, (150, 244, 214), (42, 150, 148), (220, 255, 240), 9), "cavefungus/glowcap-cap")
save(stem(7, (150, 214, 200), (60, 110, 112)), "cavefungus/glowcap-stem")
save(pearl(), "cavepearl")
mushrooms("palecap", 1, 5, (2, 5), (2, 3.6), 0.35)
mushrooms("rustcap", 2, 4, (0.8, 2.6), (3, 5), 0.25)
mushrooms("glowcap", 3, 5, (2.5, 8), (1.8, 3.8), 0.4)
pearls()

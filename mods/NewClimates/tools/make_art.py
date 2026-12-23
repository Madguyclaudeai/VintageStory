"""Draws the textures of New Climates (32x32, seamless). Run from anywhere: python3 make_art.py"""
import os
import numpy as np
from PIL import Image

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets', 'newclimates', 'textures')
N = 32


def rng(name): return np.random.default_rng(sum(ord(c) * (i + 7) for i, c in enumerate(name)))


def noise(r, cells, sx=1, sy=1):
    """Seamless value noise 0..1; sx and sy stretch it."""
    cy, cx = max(1, cells // sy), max(1, cells // sx)
    g = r.random((cy, cx))
    y, x = np.mgrid[0:N, 0:N]
    fy, fx = y / N * cy, x / N * cx
    y0, x0 = fy.astype(int), fx.astype(int)
    ty, tx = fy - y0, fx - x0
    ty, tx = ty * ty * (3 - 2 * ty), tx * tx * (3 - 2 * tx)
    a = g[y0 % cy, x0 % cx] * (1 - tx) + g[y0 % cy, (x0 + 1) % cx] * tx
    b = g[(y0 + 1) % cy, x0 % cx] * (1 - tx) + g[(y0 + 1) % cy, (x0 + 1) % cx] * tx
    return a * (1 - ty) + b * ty


def fbm(r, cells=4, octaves=4, sx=1, sy=1):
    v, a, total = 0, 1, 0
    for _ in range(octaves):
        v, total = v + a * noise(r, min(cells, N), sx, sy), total + a
        cells, a = cells * 2, a * 0.62
    v = v / total
    return (v - v.min()) / (np.ptp(v) + 1e-9)


def ramp(v, colours, steps=7):
    """Maps 0..1 to a short palette, in steps like hand-drawn pixel art."""
    v = np.clip(np.floor(v * steps) / (steps - 1), 0, 1)
    c = np.array([[int(h[i:i + 2], 16) for i in (0, 2, 4)] for h in colours], float)
    at = v * (len(c) - 1)
    lo = np.minimum(at.astype(int), len(c) - 2)
    t = (at - lo)[..., None]
    return c[lo] * (1 - t) + c[lo + 1] * t


def cracks(r, points=9):
    """Distance-to-border of seamless cells: small near cracks."""
    p = r.random((points, 2)) * N
    y, x = np.mgrid[0:N, 0:N]
    d = []
    for py, px in p:
        dy, dx = np.abs(y - py), np.abs(x - px)
        d.append(np.hypot(np.minimum(dy, N - dy), np.minimum(dx, N - dx)))
    d = np.sort(np.array(d), axis=0)
    return d[1] - d[0], np.argmin(np.array(d), axis=0)


def save(path, rgb, alpha=None):
    out = np.clip(rgb, 0, 255).astype(np.uint8)
    if alpha is not None: out = np.dstack([out, np.clip(alpha, 0, 255).astype(np.uint8)])
    path = os.path.join(ROOT, path + '.png')
    os.makedirs(os.path.dirname(path), exist_ok=True)
    Image.fromarray(out).save(path)


def ground(name, colours, cells=5, variants=2, contrast=1.0, crack=None, specks=None):
    for k in range(1, variants + 1):
        r = rng(name + str(k))
        v = (fbm(r, cells) - 0.5) * contrast + 0.5
        img = ramp(np.clip(v, 0, 1), colours)
        if crack:
            d, _ = cracks(r)
            img[d < 1.3] = np.array([int(crack[i:i + 2], 16) for i in (0, 2, 4)])
        if specks:
            colour, share = specks
            m = r.random((N, N)) < share
            img[m] = np.array([int(colour[i:i + 2], 16) for i in (0, 2, 4)])
        save(f'block/ground/{name}{k}', img)


def log(name, dark, mid, light, end, ring, pores=False):
    r = rng(name)
    bark = ramp(fbm(r, 16, 3, 1, 6), [dark, mid, light])
    if pores: bark[r.random((N, N)) < 0.03] *= 0.6
    save(f'block/log/{name}', bark)
    save(f'block/log/{name}-h', np.rot90(bark))
    y, x = np.mgrid[0:N, 0:N]
    d = np.hypot(y - 15.5, x - 15.5) + 2 * fbm(r, 4)
    rings = ramp((np.sin(d * 1.5) * 0.5 + 0.5) * 0.7 + 0.3 * fbm(r, 8), [ring, end])
    edge = np.maximum(np.abs(y - 15.5), np.abs(x - 15.5)) > 14
    rings[edge] = bark[edge]
    save(f'block/log/{name}-end', rings)


def cross(name, draw, count):
    """A plant on a clear background, drawn as stalks from the bottom."""
    for k in range(1, count + 1):
        img, alpha = np.zeros((N, N, 3)), np.zeros((N, N))
        draw(rng(name + str(k)), img, alpha)
        save(f'block/plant/{name}{k}', img, alpha)


def rgb(h): return np.array([int(h[i:i + 2], 16) for i in (0, 2, 4)], float)


def thorns(r, img, alpha):
    for _ in range(6):
        x, lean = r.uniform(4, 28), r.uniform(-0.6, 0.6)
        for y in range(31, int(r.uniform(4, 16)), -1):
            x += lean + r.uniform(-0.5, 0.5)
            xi = int(np.clip(x, 1, 30))
            img[y, xi] = rgb('5a2f52') * r.uniform(0.8, 1.15); alpha[y, xi] = 255
            if r.random() < 0.3:
                s = r.choice([-1, 1]); img[y, xi + s] = rgb('b98aa8'); alpha[y, xi + s] = 255


def glowcaps(r, img, alpha):
    for x in r.choice(np.arange(5, 27, 4), 4, replace=False):
        top = int(r.uniform(12, 24)); w = int(r.integers(2, 4))
        img[top:, x] = rgb('c9d8d0'); alpha[top:, x] = 255
        for dy in range(3):
            for dx in range(-w + (dy == 0), w + 1 - (dy == 0)):
                img[top - 2 + dy, x + dx] = rgb(['9df5e0', '5fd8c8', '3aa8a8'][dy]); alpha[top - 2 + dy, x + dx] = 255


def main():
    ground('mud', ['2f251b', '43362a', '574636', '65523f'], 4, contrast=0.8)
    ground('bogiron', ['33271c', '4a3626', '8a4a22', 'b5652a'], 6, contrast=1.1)
    ground('saltcrust', ['d9d6cf', 'eceae4', 'fbfaf7'], 5, crack='c3bfb4')
    ground('volcanicash', ['2e2d30', '3d3b3e', '4e4b4d'], 8, contrast=0.9, specks=('66605e', 0.04))
    ground('sulfurcrust', ['8f8a5c', 'c9b83e', 'e6d64a', 'f2ea86'], 6)
    ground('sinter', ['bfb4a2', 'd8cfbf', 'ece6d9'], 5, crack='a89c88')
    ground('mat-orange', ['8a4a1c', 'b9641e', 'd98a2c', 'e6ab4a'], 4)
    ground('mat-green', ['3c5a2a', '5a7a30', '86963c'], 4)
    ground('mat-teal', ['1e6a6a', '2c9088', '66b8a2'], 4)
    ground('mycelium', ['3a322c', '4c4038', '7d7264', 'b9ae9c'], 7)
    ground('blightsoil', ['1f1620', '33222f', '4a2f42', '6a3f56'], 5, crack='15100f')
    ground('hivesoil', ['4a2a1c', '6a3c24', '8a5430'], 4)
    ground('permafrost', ['4a4a4a', '66686a', '8a949a', 'b4c4cc'], 5, crack='c6d8e2')
    ground('emberash', ['1c1817', '2a2422', '3a3230'], 7, crack='d8541a')
    for c, p in {'red': ['7a3826', '94452e', 'a65438'], 'orange': ['a86236', 'bd7442', 'cc8752'], 'cream': ['c8b08c', 'd8c29e', 'e4d2b2'], 'purple': ['5c3f4a', '6e4c58', '7e5b66']}.items():
        for k in (1, 2):
            save(f'block/ground/bandedclay-{c}{k}', ramp(fbm(rng(c + str(k)), 16, 3, 6, 1), p))
    ground('pumice', ['a29c94', 'b8b2a8', 'cbc6bc'], 6, specks=('7a746c', 0.13))
    ground('mushroomstem', ['c6b89c', 'd6cab0', 'e4dac4'], 8)
    for c, p in {'red': ['7e1f1a', 'a22c22', 'bb3f2e'], 'brown': ['5a3a22', '744c2c', '8c6038'], 'violet': ['4a3468', '5e4484', '7458a0'], 'blue': ['24506a', '2f6c88', '4488a4']}.items():
        r = rng('cap' + c)
        img = ramp(fbm(r, 4), p)
        for _ in range(4):
            y, x = np.mgrid[0:N, 0:N]
            cy, cx, s = r.uniform(3, 29), r.uniform(3, 29), r.uniform(1.4, 3.2)
            if c in ('red', 'blue'): img[np.hypot(y - cy, x - cx) < s] = rgb('e6dcc8' if c == 'red' else '9fdce6')
        save(f'block/ground/mushroomcap-{c}', img)
    save('block/ground/glowgills', ramp(fbm(rng('gills'), 16, 2, 1, 8), ['3aa8a0', '6fe0cc', 'b8fff0']))
    ground('hivewall', ['5e3420', '7e4a2a', 'a0683a'], 5, crack='3a2014')
    d, _ = cracks(rng('membrane'), 7)
    save('block/ground/hivemembrane', ramp(np.clip(d / 9, 0, 1), ['b86a20', 'e09a34', 'f4c45c']), np.where(d < 1.4, 235, 150))
    for c, p, a in (('clear', ['9cb8a8', 'b8d0c0', 'd8e8dc'], 165), ('dark', ['1e2a26', '2c3c36', '46584e'], 255)):
        d, cell = cracks(rng('glass' + c), 8)
        img = ramp((cell % 5) / 5 + 0.25 * fbm(rng(c), 6), p)
        img[d < 0.9] = rgb(p[-1])
        save(f'block/ground/fusedsand-{c}', img, np.full((N, N), a))
    log('petrified', '6a4a42', '8a6a58', 'b09480', 'c49a7c', '8a5648')
    r = rng('opal')
    img = np.array(Image.open(os.path.join(ROOT, 'block/log/petrified.png'))).astype(float)
    v, hue = fbm(r, 6), fbm(r, 8)
    m = v > 0.62
    img[m] = ramp(hue, ['4ab8c8', 'c8f0e0', 'f0b0d0', 'f0e08a'])[m]
    save('block/log/petrified-opal', img)
    log('giantbone', 'b0a488', 'cabfa4', 'ddd4bc', 'd8ccb0', 'a4947a', pores=True)
    log('blightwood', '1e161c', '32242e', '4c3444', '6a4058', '2c1c28')
    log('charred', '141212', '242020', '383230', '3a3230', '1a1616')
    r = rng('vent')
    y, x = np.mgrid[0:N, 0:N]
    hole = np.hypot(y - 15.5, x - 15.5) + 3 * fbm(r, 5) < 9
    for name, p, in (('fumarole', ['8f8a5c', 'c9b83e', 'f2ea86']), ('geyser', ['bfb4a2', 'd8cfbf', 'ece6d9'])):
        img = ramp(fbm(r, 6), p); img[hole] = rgb('1c1a1c') if name == 'fumarole' else rgb('2c6a78')
        save(f'block/ground/vent-{name}', img)
    cross('blightthorns', thorns, 3)
    cross('glowcap', glowcaps, 3)

    # Items: opal and cleansing salt.
    d, cell = cracks(rng('opalitem'), 6)
    save('item/opal', ramp(fbm(rng('oi'), 5), ['4ab8c8', 'c8f0e0', 'f0b0d0', 'f0e08a']))
    save('item/cleansingsalt', ramp(fbm(rng('cs'), 10), ['cfd8c0', 'eef0dc', 'fffff4']))

    # Creature skins: one sheet of scales each, and eyes.
    r = rng('gator')
    skin = ramp(0.55 * fbm(r, 16, 3, 1, 5) + 0.45 * fbm(r, 5), ['2c261a', '40382a', '564a34', '6a5c40'])
    d, _ = cracks(r, 34)
    skin[d < 0.7] *= 0.72
    save('entity/gator/back', skin)
    save('entity/gator/belly', ramp(fbm(r, 8, 2, 6, 1), ['8a8058', 'a2966c', 'b4a87c']))
    save('entity/gator/mouth', ramp(fbm(r, 6), ['8a4a44', 'b06a60']))
    save('entity/gator/tooth', ramp(fbm(r, 6), ['d8d0b4', 'f0ead4']))
    save('entity/gator/eye', ramp(fbm(r, 3), ['b89a20', 'e0c43a']))
    for kind, p in {'green': ['3a5a20', '55802c', '7aa640'], 'brown': ['4a3820', '6a5230', '8c7044'], 'golden': ['a86a10', 'd8921c', 'f4b83a']}.items():
        save(f'entity/frog/{kind}', ramp(fbm(rng(kind), 6), p))
    save('entity/frog/belly', ramp(fbm(rng('fb'), 6), ['c8c08c', 'e0dab0']))
    save('entity/frog/eye', ramp(fbm(rng('fe'), 2), ['14100c', '2c2010']))


main()

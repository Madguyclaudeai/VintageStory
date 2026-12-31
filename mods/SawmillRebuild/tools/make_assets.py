"""Writes the mill's shapes and its sawing sound. Run from the mod folder: python3 tools/make_assets.py
North (z = 0) is the front. The shaft runs along x at height 8, the log along z above it."""
import json, math, random, struct, subprocess, tempfile, wave, os

OUT = 'assets/sawmillrebuild/'
TEX = {'wood': 'game:block/wood/debarked/oak', 'dark': 'game:block/wood/planks/generic', 'metal': 'game:block/metal/ingot/iron'}

def box(name, a, b, tex='wood'):
    d = [b[i] - a[i] for i in range(3)]
    def uv(w, h): return [0, 0, round(min(w, 16), 2), round(min(h, 16), 2)]
    f = {'north': uv(d[0], d[1]), 'south': uv(d[0], d[1]), 'east': uv(d[2], d[1]), 'west': uv(d[2], d[1]), 'up': uv(d[0], d[2]), 'down': uv(d[0], d[2])}
    return {'name': name, 'from': list(a), 'to': list(b), 'faces': {k: {'texture': '#' + tex, 'uv': v} for k, v in f.items()}}

def save(name, elements):
    used = {f['texture'][1:] for e in elements for f in e['faces'].values()}
    json.dump({'textureWidth': 16, 'textureHeight': 16, 'textures': {k: v for k, v in TEX.items() if k in used}, 'elements': elements},
              open(f'{OUT}shapes/block/{name}.json', 'w'), indent=1)

frame = []
for side, x in (('l', 1.0), ('r', 13.0)):
    frame += [
        box(f'sill-{side}', (x, 0, 0.5), (x + 2, 2, 15.5)),
        box(f'post-{side}', (x, 2, 6.5), (x + 2, 16, 9.5)),           # holds the shaft and guides the blade
        box(f'legfront-{side}', (x, 2, 0.5), (x + 2, 9.6, 2.5)),
        box(f'legback-{side}', (x, 2, 13.5), (x + 2, 9.6, 15.5)),
        box(f'braceF-{side}', (x + .3, 8, 2.5), (x + 1.7, 9.6, 6.5)),
        box(f'braceB-{side}', (x + .3, 8, 9.5), (x + 1.7, 9.6, 13.5)),
    ]
frame += [
    box('tieF', (3, 0.3, 1), (13, 1.7, 2.5)), box('tieB', (3, 0.3, 13.5), (13, 1.7, 15)),
    box('bedF', (3, 9.6, 0), (13, 10.4, 5.5), 'dark'),                # planks slide out over this one
    box('bedB', (3, 9.6, 10.5), (13, 10.4, 16), 'dark'),
    box('stopL', (4.6, 10.4, 10.5), (5.4, 11.6, 16)), box('stopR', (10.6, 10.4, 10.5), (11.4, 11.6, 16)),
]
# The sash hangs above the shaft, clear of it at the lowest point of a stroke.
blade = [
    box('sashtop', (3.1, 14.8, 7.5), (12.9, 15.6, 8.5)),
    box('sashl', (3.1, 11.4, 7.6), (3.7, 14.8, 8.4)), box('sashr', (12.3, 11.4, 7.6), (12.9, 14.8, 8.4)),
    box('blade', (7.9, 11.3, 7.2), (8.1, 14.8, 8.8), 'metal'),
] + [box(f'tooth{i}', (7.9, 11.4 + i * .6, 8.8), (8.1, 11.7 + i * .6, 9.2), 'metal') for i in range(6)]
shaft = [box('shaft1', (0, 7, 6), (16, 9, 10), 'dark'), box('shaft2', (0.01, 6, 7), (15.99, 10, 9), 'dark')]

save('sawmill', frame); save('blade', blade); save('shaft', shaft); save('sawmill-inventory', frame + shaft + blade)

# One turn of the shaft at normal speed (5 rad/s) is two strokes, each a rasp forward and a softer one back.
rate, length = 32000, 2 * math.pi / 5
n = int(rate * length); rnd = random.Random(7); low = 0.0; band = 0.0; data = []
for i in range(n * 2):                                               # the second round is kept, so the loop has no seam
    p = (i % n) / n * 4 % 1                                          # four half strokes
    back = int((i % n) / n * 4) % 2
    teeth = 0.65 + 0.35 * math.sin(2 * math.pi * 60 * 4 / 4 * (i % n) / n * 2)
    env = math.sin(math.pi * p) ** 0.8 * (0.45 if back else 1) * teeth
    white = rnd.uniform(-1, 1); k = 0.22 if back else 0.32
    low += k * (white - low); band += 0.045 * (low - band)
    data.append((low - band) * env)
data = data[n:]; top = max(map(abs, data))
with tempfile.TemporaryDirectory() as d:
    w = wave.open(d + '/s.wav', 'wb'); w.setnchannels(1); w.setsampwidth(2); w.setframerate(rate)
    w.writeframes(b''.join(struct.pack('<h', int(x / top * 26000)) for x in data)); w.close()
    subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', d + '/s.wav', '-c:a', 'libvorbis', '-q:a', '4', OUT + 'sounds/sawing.ogg'], check=True)

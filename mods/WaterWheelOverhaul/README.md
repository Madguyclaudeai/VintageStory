# Water Wheel Overhaul 0.3.0 (game 1.23)

> Made for game 1.23.0-pre.5. For game 1.22.7 use 0.1.1.

Builds on the game's own water wheel (1.23), JSON only. Plan: `Mods/Water wheel overhaul.md` in the Obsidian vault.

## What's in it
| Thing | File | Notes |
|---|---|---|
| Calm rivers | `patches/water-flowspeed.json` | Ordinary flowing water gets `flowSpeed: 1`, and the game's own small wheel accepts anything above 0.5, as ours do. Rapid water still gives about twice the power. |
| Bronze hubs | `patches/hubs.json` | Tin, bismuth and black bronze small 4-way hubs (smithing). Two bronze hubs on an axle start our small bronze wheel; iron and better hubs still start the game's wheel. |
| Large hub | `itemtypes/hub-large4way.json`, `recipes/grid/hub-large4way.json` | Iron, meteoric iron or steel. Grid: hammer, a small hub and two metal plates of the same metal. Two on an axle start the large wheel. |
| Our wheels | `blocktypes/waterwheel.json` | Small bronze wheel (3 blocks, any wood) and large wheel (5 blocks, strong woods, 5/3 of the game's materials). Run on the game's `BlockWaterwheel` / `MPWaterWheel`. Looks follow the materials used, like the game's wheel. |
| Large wheel model | `shapes/block/waterwheel5m.json`, `-collision.json` | Its own model (24 paddles, 8 spokes a side, brace ring, metal straps), made by `tools/gen_waterwheel_shapes.py`. |
| Handbook | `lang/en.json` | The game's "Building a Water Wheel" page now lists all three wheels. |

There is no small iron wheel of our own any more: the game's wheel is the small iron wheel.

## Install for testing
1. Zip the **contents** of this folder (`modinfo.json` and `assets/` at the top level of the zip).
2. Put the zip in `%appdata%\VintagestoryData\Mods`.
3. Start a creative world on 1.23.0-pre.5.

## What to test
1. **Loads cleanly.** No errors about `waterwheeloverhaul` in `server-main.log` or `client-main.log`.
2. **Bronze wheel.** Smith two tin bronze small hubs, place a horizontal axle above flowing water, hold the hubs and right-click the axle. Build it up with right-clicks (Ctrl + right-click in creative skips the cost). It should look like the game's wheel, with bronze hubs.
3. **Game's wheel.** Same with iron hubs: you get the game's own wheel. It should now turn in an ordinary (calm) river, not only in rapids.
4. **Large wheel.** Make two large hubs (hammer, small iron hub, two iron plates), fit them to an axle with a clear circle 5 blocks across. Build it and look at the model while it turns. Report anything odd.
5. **Rapid water is stronger.** `flowrate` in the block info is about twice as high in rapid water.

Tested on the 1.23.0-pre.5 server (no screen): all hub mappings, building on an axle, the space check, drops, and that all three wheels turn in calm and rapid water. The large wheel model was only checked in our own drawing tool.

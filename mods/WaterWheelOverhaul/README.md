# Water Wheel Overhaul (test build 0.1.1)

A JSON-only first version of the water wheel mod. Plan: `Mods/Water wheel overhaul.md` in the Obsidian vault.

## What's in it
| Thing | File | Notes |
|---|---|---|
| Our wheel family | `assets/waterwheeloverhaul/blocktypes/waterwheel.json` | Bronze 3m, iron 3m, iron 5m. Runs on the vanilla `BlockWaterwheel` / `MPWaterWheel` classes. |
| 5m model | `assets/waterwheeloverhaul/shapes/block/waterwheel5m.json` | **Placeholder**: the vanilla 3m model stretched by 5/3, made with `tools/gen_waterwheel_shapes.py`. |
| Recipes | `assets/waterwheeloverhaul/recipes/grid/waterwheel.json` | Axle-blocks for each wheel |
| Bronze hubs | `assets/waterwheeloverhaul/patches/bronze-hubs.json` | Adds tin, bismuth and black bronze to the small 4-way hub and its smithing recipe |
| Hide vanilla wheel | `assets/waterwheeloverhaul/patches/hide-vanilla-waterwheel.json` | Removes it from the creative menu and handbook and disables its recipe |
| Calm water power | `assets/waterwheeloverhaul/patches/water-flowspeed.json` | Ordinary flowing water gets `flowSpeed: 1`; our wheels accept anything above 0.5 |

## Install for testing
1. Zip the **contents** of this folder (`modinfo.json` and `assets/` at the top level of the zip), or copy the folder as is.
2. Put the zip or folder in `%appdata%\VintagestoryData\Mods`.
3. Start a creative world on 1.22.7.

## What to test
1. **Loads cleanly.** No errors about `waterwheeloverhaul` in `%appdata%\VintagestoryData\Logs\server-main.log` or `client-main.log`.
2. **Vanilla wheel hidden.** "Small water wheel" from vanilla is gone from the creative menu and handbook; its recipe no longer shows.
3. **Our wheels exist.** Search the creative menu for "water wheel": small bronze, small (iron), large.
4. **Builds.** Place each axle-block next to flowing water and build it up with right-clicks (in creative, Ctrl + right-click skips the material cost).
5. **Turns in calm water.** A finished 3m wheel with its paddles in ordinary flowing (not still) water turns slowly. Look at it with the debug info (`/debug` in creative, or entity debug mode) to see `flowrate` and `torque`.
6. **Rapid water is stronger.** Same wheel in rapid water turns harder (about 2.7 times the flow rate).
7. **5m wheel.** Turns and looks roughly right. Report anything odd about the model.
8. **Bronze hubs.** Tin bronze hub appears in the smithing recipe list for bronze ingots.

## Known limits of this test build
- **Bronze and iron give the same power.** The vanilla wheel has no power multiplier; a lower bronze output needs the C# subclass (next milestone).
- **5m model is a stretched placeholder.** A real model comes later.
- **5m placement check is 3m-sized.** The vanilla block only checks a 3m circle when you place it. The wheel still reports "blocked" if anything solid sits in its 5m circle once built.
- **Vanilla recipe is disabled by index** (`/21` in `recipes/grid/mechpowerblocks.json`). Re-check after game updates.
- Wheels already built in existing worlds stay vanilla wheels.

# River Life: Fishing

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

Rivers get their own fish and seasonal runs, the current decides where fish gather, and traps catch while you are away. Works alone with vanilla water; it comes into its own with [River Currents](../RiverCurrents), whose rivers it reads from the water blocks. One of three separate River Life mods, with [Travel](../RiverTravel) and [Panning](../RiverPanning).

## What's in it

**River fish.** Grayling in cold rivers, barbel in temperate ones, tigerfish in hot ones. They bite only where water runs: about 45% of the catch there. Ponds and the sea are unchanged.

**Runs.** Coho salmon swim up cold rivers in autumn, shad up mild rivers in spring. During a run they are 70% of the catch and bite 2.5 times as fast.

**Good spots** shorten the wait. Nothing is worse than before.

| Spot | Bonus |
|---|---|
| Calm pool within 8 blocks of rapids | +60% |
| River mouth in open water | +40% |
| Behind a rock, with the river running past on both sides | +30% |
| River at least 4 deep | +20% |

The first time your bobber lands in each kind of spot, the game tells you.

**Fish traps** (reed tops, sticks, rope) stand in water and catch about 1 fish a day in a river, half that in still water. Spots and runs count too. A trap stops at 4 fish, which keep fresh until you come back. **Stake weir** panels (sticks) joined to it add 10% each, up to 8. Traps within 6 blocks share their fish. Pike and larger fish don't fit.

## Settings
`ModConfig/riverfishing.json`: `SpotBonus`, `RiverFishShare`, `SeasonalRuns`, `TrapFishPerDay`, `TrapCapacity`, `WeirBonusPerPanel`, `SpotHints`.

## For other mods
- **Add a run:** put a file in `config/fishruns/` with `code`, `fish` (entity code), `season` (Spring, Summer, Fall, Winter), and optionally `minTemp`, `maxTemp` (yearly average), `share`, `abundance`. Name it with the lang keys `riverfishing:run-<code>` and `riverfishing:hint-run-<code>`.
- **Add a river fish:** give an `EntityFish` entity the attribute `riverOnly: true`, `baitTags` and a climate in its spawn conditions.

## Building and testing
Set `VINTAGE_STORY` to the game folder and run `dotnet build -c Release`; the zip lands in `bin/`. `tools/gen_assets.py` writes the JSON and textures. `/fishingtest` on a server console runs the checks and `/fishingtest spot <x> <z>` shows what the fishing at a place is like; results go to the server log.

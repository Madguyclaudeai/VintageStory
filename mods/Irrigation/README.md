# Irrigation

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.2.

Water fields the way farmers did: dig ditches from a river, pond or canal, open and close them with gates, and lift water to higher fields with a bucket wheel or a water screw. Farmland in hot, dry climates dries out faster than vanilla, which makes irrigation worth building there. Works alone with vanilla water; with [River Currents](../RiverCurrents) installed, ditches also fill from its rivers and canals.

## What's in it

| Block | How you get it | What it does |
|---|---|---|
| Irrigation ditch | Sneak + right-click soil or farmland with a shovel | Fills from water on its own level, waters farmland up to 4 blocks away |
| Ditch gate | Planks and sticks | Right-click to open or close; everything behind a closed gate dries out |
| Wooden aqueduct | 5 planks make 4 | Carries water above the ground; doesn't water farmland |
| Noria | Planks, 4 buckets, wooden axle | Bucket wheel turned by the current, lifts water 3 blocks |
| Water screw | Planks, resin, wooden axle | Mechanical power lifts water up to 8 segments high |

**No upkeep.** Nothing silts up, wears out or needs reopening.

### Ditches, gates and aqueducts
- They join by themselves, on the same level and down one-block steps. Water never runs uphill.
- Water runs up to 200 blocks from where it enters.
- A frozen source stops the ditch until it thaws.
- The water in them is a block state, not liquid blocks: channels never spill and never make new water sources.
- Digging up a ditch gives the soil back. A ditch dug from worked farmland gives back poor soil (vanilla farmland gives back nothing).

### Moisture
| Blocks from the water | 1 | 2 | 3 | 4 |
|---|---|---|---|---|
| Pond or river (vanilla, unchanged) | 75% | 50% | 25% | 0% |
| Running ditch | 90% | 75% | 60% | 45% |

### Drying
Vanilla farmland dries out in 4 days everywhere. Here it dries up to 3 times as fast where it is both hot (from 15 °C, full effect at 32 °C) and dry (yearly rainfall under 45%, full effect at 15%). Cool or rainy places keep the vanilla rate, and so does crop growth. Farmland shows the current rate when you look at it.

### Rice paddies
Rice within 2 blocks of a running ditch stands in water: full moisture and 25% faster growth. Rice elsewhere grows as in vanilla.

### Noria
Put the axle two blocks above the surface of flowing water, lying across the current, with free space for a wheel 5 blocks wide. It fills aqueducts beside the wheel, one block higher than the axle. Any flowing fresh water turns it; still ponds don't.

### Water screw
Stack segments, stand the bottom one in water, put an outlet segment on top, and turn it with an axle from above.

## Config
`ModConfig/irrigation.json`: channel length, ditch moisture per block, drying multiplier and its climate limits, paddy reach and bonus, screw height and minimum speed. `MaxDryingMultiplier: 1` turns faster drying off.

## Code
- `src/ChannelNetwork.cs`: decides which channels hold water. Runs only when a channel or something beside it changes, plus a slow self-check.
- `src/FarmlandPatches.cs`: Harmony patches on farmland (water distance, moisture step, rice growth, info text, paddy water). Other mods that change farmland moisture may conflict.
- `tools/gen_shapes.py` writes every shape.

## Testing
`/irrigationtest` (console or admin) builds a field in the sky beside the world spawn, checks every part of the mod and writes PASS/FAIL lines to the server log. `tools/headless/` has the script for a headless run through Debug Export.

## Build
Needs the .NET 10 SDK. Set `VINTAGE_STORY` to the game folder, or copy the game DLLs into `lib/`, then `dotnet build -c Release`. The zip is written to `bin/Irrigation.zip`.

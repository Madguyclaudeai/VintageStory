# Smooth Terrain

Softens the block steps of the land. Works on its own, on any land: vanilla, Terrain Overhaul or another mod's.

- **Layers.** Soil, forest floor, sand and gravel slope in layers an eighth of a block high, on hillsides, shores and riverbanks. The upper edge of each step is cut down and the lower side raised, so the land keeps its height. Where the ground starts to climb steeply, each block rises twice as much as the one before: 1/8, 1/4, 1/2 and then the slope itself.
- **What stays.** Cliffs and other rock stay exactly as they were made. Dips and bumps only get a softer edge. Meteorite craters and the ground right around them are left alone.
- **Soil clumps.** Digging takes one soil layer at a time and gives a clump. 8 clumps make a soil block, and a soil block makes 8 clumps. Place clumps to build layers up; the 8th makes a full block.
- **Building.** Plants, loose stones and snow rest on layers. Anything else you put on a layer fills it up to a full block, so nothing floats. Blocks replace layers up to half a block high. A hoe turns a layer into farmland.

New land is smoothed as it is made. For land that already exists:

| Command | What it does |
|---|---|
| `/smooth area <radius>` | Smooths the loaded land around you. |
| `/smooth undo <radius>` | Takes the layers away again, and puts cut blocks back whole. |
| `/smooth stats <radius>` | Counts them and looks for faults. |

Run `/smooth undo` where you want whole blocks back before you remove the mod. `/smooth undo` also takes layers you built yourself: up to 4 high they go, higher ones become whole blocks.

Land smoothed by 0.1.0 stays as it is until you run `/smooth area` on it, which does it over the new way.

Versions 0.1.0 to 0.4.0 also put half rock blocks on cliffs. This version doesn't make them any more. To get rid of those in land you already have, run `/smooth undo` and then `/smooth area`. Hills and cliffs that 0.3.0 and 0.4.0 moved stay moved, and new land may meet them with a step.

`ModConfig/smoothterrain.json`: `Layers` (true or false) and `RampLength` (how many blocks away a step is felt, 1 to 8, normally 6).

## Limits
- A slope of one block per block stays stepped: there is no room for a ramp.
- Blocks next to water are never cut.
- Steps of 3 blocks or more stay as they are.
- High fertility soil and terra preta get no layers.
- Around tree trunks and bushes the ground keeps its old height.
- Smooth land has more faces to draw. The cost in frames has not been measured.

## Building and testing
`VINTAGE_STORY=<game folder> dotnet build -c Release` makes `bin/SmoothTerrain.zip`. `tests/SmoothTest` is a server mod with the checks, `tests/SmoothView` draws pictures.

The pass runs in `NeighbourSunLightFlood` at -0.1, after trees and plants and before the first snow. It costs about 1 ms per chunk column.

Layers 5 to 7 are what is left of a cut block, layers 1 to 4 lie on the ground. Chunks done this way are marked `smoothterrain:cut`; without the mark all layers are read as lying on the ground, as in 0.1.0.

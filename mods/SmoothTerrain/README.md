# Smooth Terrain

Softens the block steps of the land. Works on its own, on any land: vanilla, Terrain Overhaul or another mod's.

- **Layers.** Soil, forest floor, sand and gravel slope in layers an eighth of a block high, on hillsides, shores and riverbanks. Rock stays blocky.
- **Soil clumps.** Digging takes one soil layer at a time and gives a clump. 8 clumps make a soil block, and a soil block makes 8 clumps. Place clumps to build layers up; the 8th makes a full block.
- **Building.** Plants, loose stones and snow rest on layers. Anything else you put on a layer fills it up to a full block, so nothing floats. Blocks replace layers up to half a block high. A hoe turns a layer into farmland.
- **Cliff pieces.** Sheer rock faces (at least 4 blocks, 2 up for each one across) get half, corner and inner corner pieces in the kind of rock they stand on. They drop half of what the rock drops and can't be crafted.

New land is smoothed as it is made. For land that already exists:

| Command | What it does |
|---|---|
| `/smooth area <radius>` | Smooths the loaded land around you. |
| `/smooth undo <radius>` | Takes the layers and pieces away again. |
| `/smooth stats <radius>` | Counts them and looks for faults. |

Run `/smooth undo` where you want whole blocks back before you remove the mod. `/smooth undo` also turns layers you built yourself into flat ground.

`ModConfig/smoothterrain.json`: `Layers`, `CliffPieces` (true or false) and `RampLength` (how many blocks away a step is felt, 1 to 8, normally 6).

## Limits
- A slope of one block per block stays stepped: there is no room for a ramp.
- High fertility soil and terra preta get no layers.
- Around tree trunks and bushes the ground keeps its old height.
- Smooth land has more faces to draw. The cost in frames has not been measured.

## Building and testing
`VINTAGE_STORY=<game folder> dotnet build -c Release` makes `bin/SmoothTerrain.zip`. `tests/SmoothTest` is a server mod with the checks, `tests/SmoothView` draws pictures.

The pass runs in `NeighbourSunLightFlood` at -0.1, after trees and plants and before the first snow. It costs about 0.8 ms per chunk column.

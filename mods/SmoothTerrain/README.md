# Smooth Terrain

Softens the block steps of the land. Works on its own, on any land: vanilla, Terrain Overhaul or another mod's.

- **Shape.** Hills get even slopes. Where flat ground meets steep ground, each block across rises twice as much as the one before: 1/8, 1/4, 1/2, 1, 2 and then the steep part itself. Cliffs that the land already has (drops of 8 blocks or more) are made straight and sheer. Steep hillsides stay slopes and keep their soil; no new cliffs are made. Water, land under the sea, and ground with a building on it stay where they are. New land only.
- **Layers.** Soil, forest floor, sand and gravel slope in layers an eighth of a block high, on hillsides, shores and riverbanks. The upper edge of each step is cut down and the lower side raised, so the land keeps its height. Rock stays blocky.
- **Soil clumps.** Digging takes one soil layer at a time and gives a clump. 8 clumps make a soil block, and a soil block makes 8 clumps. Place clumps to build layers up; the 8th makes a full block.
- **Building.** Plants, loose stones and snow rest on layers. Anything else you put on a layer fills it up to a full block, so nothing floats. Blocks replace layers up to half a block high. A hoe turns a layer into farmland.
- **Cliff pieces.** Sheer rock faces (at least 4 blocks, 2 up for each one across) are straightened: bumps are cut off and hollows are filled. The pieces are made of the same rock, drop half of what it drops and can't be crafted.

New land is smoothed as it is made. For land that already exists:

| Command | What it does |
|---|---|
| `/smooth area <radius>` | Smooths the loaded land around you. |
| `/smooth undo <radius>` | Takes the layers and pieces away again, and puts cut blocks back whole. |
| `/smooth stats <radius>` | Counts them and looks for faults. |

The commands only handle layers and cliff pieces. They don't move slopes or cliffs, neither to make them nor to put them back. New land runs up to old land without a step.

Run `/smooth undo` where you want whole blocks back before you remove the mod. `/smooth undo` also takes layers you built yourself: up to 4 high they go, higher ones become whole blocks.

Land smoothed by 0.1.0 stays as it is until you run `/smooth area` on it, which does it over the new way.

`ModConfig/smoothterrain.json`: `ReshapeSlopes` (the slopes and cliffs), `Layers`, `CliffPieces` (all true or false) and `RampLength` (how many blocks away a step is felt, 1 to 8, normally 6).

## Limits
- A slope of one block per block stays stepped: there is no room for a ramp.
- Blocks next to water are never cut, and neither are the top blocks of a cliff's rock.
- Soil on a cliff isn't carved.
- A wall can cut into a cave, which then opens in its face.
- High fertility soil and terra preta get no layers.
- Around tree trunks and bushes the ground keeps its old height.
- Smooth land has more faces to draw. The cost in frames has not been measured.

## Building and testing
`VINTAGE_STORY=<game folder> dotnet build -c Release` makes `bin/SmoothTerrain.zip`. `tests/SmoothTest` is a server mod with the checks, `tests/SmoothView` draws pictures.

The shape comes from `LandShaper`. `GroundNotes` writes down the height of every column at the end of the `Terrain` pass, and `ShapeWorldgen` moves the ground at the start of `TerrainFeatures` (order 0.02), before ores, ponds, buildings and plants. It reads only those notes from the chunks around it, so the land doesn't depend on which chunk is made first. The wanted height is kept in eighths for the layers. It costs 3.5 to 4 ms per chunk column.

The layer pass runs in `NeighbourSunLightFlood` at -0.1, after trees and plants and before the first snow. It costs 1 to 2 ms per chunk column.

Layers 5 to 7 are what is left of a cut block, layers 1 to 4 lie on the ground. Chunks done this way are marked `smoothterrain:cut`; without the mark all layers are read as lying on the ground, as in 0.1.0.

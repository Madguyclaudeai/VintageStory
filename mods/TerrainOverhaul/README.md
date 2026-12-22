# Terrain Overhaul

Reshapes newly generated land. Design: `Mods/Terrain overhaul.md` in the knowledge base vault. Needs **Overhaul Core**. Works with or without River Currents.

## Valleys (0.1.1)
Valleys follow the planned rivers. With River Currents the rivers run in them; without it they are dry, or hold whatever water the game puts there.

| Where | Shape |
|---|---|
| Mountains | Steep V, rounded shoulders. The river climbs faster than on flat land, so it runs up into the mountains |
| Cold mountains | Wide U with a flat floor |
| Lowlands | Broad and shallow with a flat floodplain |
| Some warm, dry areas | Canyon with level rock ledges, cut deeper than the river would be otherwise |
| Anywhere | Side valleys and dry washes without a river |

Some valley sides have river terraces.

How it works: right after the game makes its rock terrain (Terrain pass, order 0.02), each column near a river is squeezed down toward the valley floor. Hills keep their bumps, only lower, and overhangs stay. Rock layers, caves, ores, soil and plants are generated afterwards. Low ground beside a river is raised a little so rivers don't run between thin walls.

- Only new chunks change. Best in a new world: at the edge of land explored before installing the mod, a valley can start abruptly.
- Valleys fade out before story locations.
- Config `ModConfig/terrainoverhaul.json`: `Valleys`, `ValleyWidth`, `DryValleys`, `CanyonShare`, `CanyonDepth`, `TerraceShare`.
- Commands (server control privilege, also from the console): `/valley near`, `/valley probe`, `/valley map [radius] [blocksPerPixel] [east] [south]`, `/valley tour [radius]` (generates, checks and draws the nearest valley of each kind), `/valley stats`.

## Build
.NET 10 SDK, `VINTAGE_STORY` set to the game folder, then `dotnet build -c Release`. Output: `bin/TerrainOverhaul.zip`.

# Terrain Overhaul

Reshapes newly generated land. Design: `Mods/Terrain overhaul.md` in the knowledge base vault. Needs **Overhaul Core**. Works with or without River Currents.

## Valleys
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

## Low ground and lakes (0.2.x)
The game floods all ground below sea level, inland too. This mod replaces that inland: low ground only holds water where something supplies it.

- **Sources:** the sea, a planned river that reaches the low ground, a channel that carries snowmelt from cold mountains (the channel itself is dry for now, the lake is permanent), or a climate rainy enough to keep a lake filled (50% rainfall in hot land, less where it is colder).
- Water spreads from its source through connected low ground for up to about 600 blocks. Other low ground is dry, down to 25 blocks below sea level.
- Where a lake and dry low ground would meet, the land rises to sea level between them, so no water stands beside a drop.
- Canyons and side valleys without a river cut below sea level too, once they are well away from water.
- The sea and its bays stay as the game makes them.
- Digging through the rim of a lake still lets its water into the dry side, as with any vanilla lake.

How it works: `Hydrology` answers "wet or dry" on a 32-block grid from the planned terrain and rivers, so every chunk agrees. `LowGroundLayers` undoes the block layer step's habit of filling low ground with rock where rainfall is under 50%.

## Notes
- Only new chunks change. Best in a new world: at the edge of land explored before installing the mod, a valley can start abruptly.
- Valleys fade out before story locations.
- Config `ModConfig/terrainoverhaul.json`: `Valleys`, `ValleyWidth`, `DryValleys`, `CanyonShare`, `CanyonDepth`, `TerraceShare`, `FedLakes` (false keeps the game's own lakes), `SnowmeltLakes`, `DryDepth`, `LakeRainfall`.
- Commands (server control privilege, also from the console): `/valley near`, `/valley probe`, `/valley map [radius] [blocksPerPixel] [east] [south]`, `/valley tour [radius]` (generates, checks and draws the nearest valley of each kind), `/valley stats`.

## Build
.NET 10 SDK, `VINTAGE_STORY` set to the game folder, then `dotnet build -c Release`. Output: `bin/TerrainOverhaul.zip`.

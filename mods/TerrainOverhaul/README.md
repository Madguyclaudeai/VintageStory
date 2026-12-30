# Terrain Overhaul

> **0.13.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.12.0.

Reshapes newly generated land. Design: `Mods/Terrain overhaul.md` in the knowledge base vault. Needs **Overhaul Core**. Works with or without River Currents.

## Mountains (since 0.4.0)
Mountain ranges replace the game's own mountain landforms.

- **With World Layout** ranges stand where its plates put them: along coasts, where continents met, and old ranges inland. **Without it** winding ranges cover about a third of the land.
- Young ranges are steep, with sharp crests, spurs and gullies. Old ranges are lower and rounded.
- The land around a range lies low, and young ranges break into separate peaks with passes.
- Heights scale with the world height: about 120 blocks from foot to peak at 256, about 220 at 384.
- New worlds taller than 256 keep their sea at y=110 (`LowerSea`), so the extra height goes to the mountains. Oceans are as deep as before; the ground under the sea level is as deep as in a 256 world. The sea level is stored in the save.
- Ranges fade out near story locations.
- The game's island and lake landforms are replaced by flat land too, as they put water anywhere.
- A world made before 0.4.0 keeps its old land (stored in the save), so new chunks still fit it.

## Plateaus, mesas and buttes (since 0.6.0)
Raised flat land on about a tenth of all land, and a sixth of dry land, away from coasts and ranges.

- **Dry country:** sheer cliffs with level rock ledges over a slope of rubble, often in two storeys. Side canyons cut into the edge, and mesas and buttes stand in front of it.
- **Wet country:** steep green slopes instead of cliffs. Rivers from the top come down in rapids and falls.
- Heights scale with the world height: about 40 to 75 blocks at 256, 60 to 120 at 384.
- Only in worlds made with 0.6.0 or later (stored in the save).

## Badlands (since 0.7.0)
A net of sharp ridges and gullies with flat pans between, on about 7% of dry land, away from coasts, ranges and plateaus.

- Slopes are bare rock in level bands of claystone, sandstone and shale. Only common rock is used, so badlands give away nothing rare. Flat remains of the old surface keep their soil.
- Ridges stand about 25 to 40 blocks high at 256, about 45 to 75 at 384.
- Only in worlds made with 0.7.0 or later (stored in the save).

How it works: `BadlandField` shapes the ground with everything else, `BadlandLayers` swaps the rock after the game's rock layers (Terrain pass, 0.15), and `BadlandBare` takes the soil off the slopes after the block layers (0.402).

## Rift valleys (since 0.8.0)
A few long rifts inland, on up to 1% of the land, often more than 10,000 blocks long.

- A broad low floor about 1,000 blocks wide lies between raised shoulders. One side falls in a single high wall, the other in two steps with a bench between, and the sides change over along the rift. Ravines cut back into the walls.
- Long basins in the floor become lakes where rivers or rain feed them, by the same rules as other low ground. Otherwise they are dry, down to 25 blocks below sea level.
- World Layout's own rifts lie almost entirely at sea, so this mod lays its own lines.
- Only in worlds made with 0.8.0 or later (stored in the save).

## Plains and rolling hills (since 0.9.0)
The game's ordinary land is mostly small, crowded lumps. Away from the coast, about a third of the land is now open plains (long low swells, some wide hollows that can hold a lake) and about a quarter rolling hills (rounded, about 20 to 50 blocks high, with dales between). The rest stays as the game makes it. Only in worlds made with 0.9.0 or later (stored in the save).

## Planned ground (since 0.12.0)
When `PlannedGround` in Overhaul Core is in use (Smooth Terrain is installed), mountains and valleys start from the game's ground between whole blocks, and the result is stored there before it is rounded. The land can then differ by a block from what the same world gets without Smooth Terrain. Otherwise nothing changes.

## Salt lakes (since 0.11.0)
Wide shallow basins in dry inland country, away from ranges, plateaus and badlands. The rivers around end there instead of cutting through to the sea.

- The lake is salt water, about 200 to 400 blocks across and up to 12 deep, in a flat pan covered with a one-block crust of halite: solid near the shore, in patches further out.
- With World Layout about one in 20 to 25 squares of 5 by 5 km has one. Without it they are rarer, as the game's own dry areas are small.
- Only in worlds made with 0.11.0 or later (stored in the save).

How it works: `SaltLakeField` shapes the basin and tells the river planner where rivers end (`RiverRouting.EndLakes`). `SaltLakeLayers` lays the crust and the salt water after the block layers (Terrain pass, 0.403).

## Valleys
Valleys follow the planned rivers. With River Currents the rivers run in them; without it they are dry, or hold whatever water the game puts there.

| Where | Shape |
|---|---|
| Mountains | Steep V, rounded shoulders. The river climbs faster than on flat land, so it runs up into the mountains |
| Cold mountains | Wide U with a flat floor |
| Lowlands | Broad and shallow; the floodplain climbs one block per 15 from the bank |
| Some warm, dry areas | Canyon with level rock ledges, cut deeper than the river would be otherwise |
| Anywhere | Side valleys and dry washes without a river |

Some valley sides have river terraces. A valley is at most 300 blocks wide on each side of its river. Valley floors make room for the river's planned width, up to 96 blocks on great rivers.

How it works: right after the game makes its rock terrain (Terrain pass, order 0.02), each column near a river is squeezed down toward the valley floor. Hills keep their bumps, only lower, and overhangs stay. Rock layers, caves, ores, soil and plants are generated afterwards. Low ground beside a river is raised a little so rivers don't run between thin walls.

## Low ground and lakes (0.2.x)
The game floods all ground below sea level, inland too. This mod replaces that inland: low ground only holds water where something supplies it.

- **Sources:** the sea, a planned river that reaches the low ground, a channel that carries snowmelt from cold mountains (the channel itself is dry for now, the lake is permanent), groundwater, or a climate rainy enough to keep a lake filled (50% rainfall in hot land, less where it is colder).
- Water spreads from its source through connected low ground for up to about 600 blocks. Other low ground is dry, down to 25 blocks below sea level.
- Where a lake and dry low ground would meet, the land rises to sea level between them, so no water stands beside a drop.
- Canyons and side valleys without a river cut below sea level too, once they are well away from water.
- The sea and its bays stay as the game makes them.
- Digging through the rim of a lake still lets its water into the dry side, as with any vanilla lake.

How it works: `Hydrology` answers "wet or dry" on a 32-block grid from the planned terrain and rivers, so every chunk agrees. `LowGroundLayers` undoes the block layer step's habit of filling low ground with rock where rainfall is under 50%.

## Groundwater, wells and springs (since 0.10.0)
All land has groundwater under it: a few blocks down in wet lowlands, 20 to 45 down in deserts, deep under mountains, and close to the surface beside lakes and the sea.

- **Wells:** dig a narrow hole (up to 2x2) down to the groundwater. About 8 seconds after the last block is dug, water seeps in from the bottom, one block at a time, up to 3 deep. It fills again when water is taken. Drops spray from the block when you dig just above the water.
- **What stays dry:** wider holes such as cellars, holes with a paved floor, and mine shafts. Water only comes in through the first 5 blocks under the groundwater's surface, so a shaft that is dug on drains again. A block dug out of the side of a well drains it down to that height.
- **Springs:** small pools at the foot of slopes where the groundwater reaches the surface, about one or two per square kilometre. A brook runs from each to the next river or lake, or until it soaks away.
- **Groundwater lakes:** low ground that lies under the groundwater holds a lake, even far from rivers.
- Wells work in every world. Springs and groundwater lakes only appear in worlds made with 0.10.0 or later (stored in the save).

How it works: `WaterTable` works out the height from the planned land and the climate. `Springs` lays brooks out on the planned land and `SpringWorldgen` digs them after River Currents' rivers (Terrain pass, 0.06). `Wells` keeps the wells of a chunk column in its map chunk; `Wells.IsWell` and `Wells.LevelAt` are there for other mods.

## Notes
- Only new chunks change. Best in a new world: at the edge of land explored before installing the mod, a valley can start abruptly.
- Valleys fade out before story locations.
- Config `ModConfig/terrainoverhaul.json`: `Mountains`, `MountainHeight`, `Plateaus`, `Badlands`, `Rifts`, `Lowlands`, `SaltLakes`, `LowerSea`, `Valleys`, `ValleyWidth`, `DryValleys`, `CanyonShare`, `CanyonDepth`, `TerraceShare`, `FedLakes` (false keeps the game's own lakes), `SnowmeltLakes`, `DryDepth`, `LakeRainfall`, `GroundwaterLakes`, `SpringShare`, `Wells`.
- Commands (server control privilege, also from the console): `/valley near`, `/valley probe`, `/valley map [radius] [blocksPerPixel] [east] [south]`, `/valley tour [radius]` (generates, checks and draws the nearest valley of each kind), `/valley stats`, `/groundwater here` (how deep a well must be), `/groundwater springs [radius]`.

## Build
.NET 10 SDK, `VINTAGE_STORY` set to the game folder, then `dotnet build -c Release`. Output: `bin/TerrainOverhaul.zip`.

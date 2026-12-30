# Overhaul Core

> **0.9.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.8.1.

Shared library for the overhaul mods. By itself it changes nothing in a world; it only adds the `/planet` command.

## River routing
`RiverRouting` (server mod system) holds the one river plan of a world: `EnsureReady()`, then `Planner` and `Terrain`. The code comes from River Currents 0.4.19 and gives the same rivers when no other mod changes the options.

- `RiverPlanner`: rivers on a 64-block grid, from springs down to the sea or a lake. Routes are planned on the ground the game makes, shaped by `Shaper` if a mod sets one, before valleys are cut.
- `ExactTerrain`, `TerrainEstimate`: that ground height, worked out without generating chunks.
- `PlannedGround` (0.8.0): the ground of each new chunk between whole blocks, for mods that lay thin layers. It is worked out right after the game makes the land (Terrain pass, 0.01) and kept with the map chunk, 2 KB each. A mod that shapes land later in that pass reads it, changes it and writes it back. Only done when Smooth Terrain is installed or a mod sets `Wanted`. About 4 ms per chunk.
- `RiverRouting.EndLakes` (0.7.2): lets a mod name inland lakes where rivers end as they do in the sea. Such places count as sea for the planner (`NodeInfo.Sea`, `IsSea`), so River Currents makes a salty mouth there.
- `MapLayers.Read` (0.7.1): the only safe way to read the game's map layers, which keep random state in fields.
- `GreatRivers` (0.7.0): the one or two largest rivers of each big continent. They are planned for the whole planet at once, only in new worlds that have a planet layout (World Layout). `Edge.Great` is their size, 0 on other rivers.
- `Edge.Width`: width of the water in blocks, 2 to 32 on ordinary rivers and 40 to 96 on great ones. Mods that carve rivers or valleys should use it, so that they fit together. `Discharge` means nothing on a great river.
- `PlanFor(..., dry: true)` also returns channels without a river (`Discharge` 0): side valleys and desert washes. Plain plans never contain them.
- `IRiverProfile`: lets a mod cut rivers deeper (canyons, mountain valleys). Set it, and `SpringChance`, in `StartServerSide`.
- `IGroundShaper` (`RiverRouting.Shaper`): lets a mod raise or lower the ground rivers are planned on, such as mountain ranges. Set it in `StartServerSide`.
- A river never runs above the ground on its way. Where it leaves a hollow over a rim, it cuts through the rim and down the far slope, however high they are.
- Use `PlaceKeys.Comparer` for every dictionary keyed by `RiverPlanner.Key`. The plain hash of such a key is the same for thousands of neighbouring places.

Difference from 0.4.19: clearing the full water level cache no longer throws for the node being looked up.

## Rooms
`RoomFinder` (mod system, server and client) tells what kind of place a position is. Code in `src/Rooms`.

- `Look(pos)` returns a `Place`: `Outdoors`, `Sheltered` (a roof over most of the 5 by 5 columns around it) or `Room` (sealed). Null if the chunk isn't loaded.
- `Place.Space` holds the facts of a room: `Volume`, `CoolingFaces`, `OtherFaces`, `SunnyShare`, `DraftyDoors`, `Features`. There are no room types; each mod decides what the facts mean to it. Check `Unsure` before acting on a room at the edge of the loaded world.
- A room can be any shape, up to 20,000 blocks of air and 96 blocks long.
- Whatever seals for the game seals here. So do solid doors the game ignores, such as the crude door (they are listed in `DraftyDoors`), and slabs, stairs and chiselled blocks wherever their shapes close the gap. Barred, windowed trapdoor and ruined doors stay holes.
- Give a block the attribute `"roomFeature": "yourcode"` and it shows up in `Features` of the room it stands in or whose wall it is part of.
- `FindLeak(pos)` finds the nearest way out of a place that isn't sealed.

Answers are remembered until a block changes in any chunk the room touches, and looked at again 1, 10 and 60 seconds after a change, because the game relights slowly after a big one.

## Planet
`PlanetSystem` (server mod system) answers questions about the world as a whole, before any of it is generated: `Planet.Latitude(z)` and `Planet.At(x, z)` (distance to the coast, sea depth, climate, mountains, rifts, continent). World Layout provides the plan with `Provide(...)`. Without it `Planet` reads the game's own maps: sea, climate and latitude are right, `IsPlanned` is false and there are no continents. All code is in `src/Planet/`.

- `/planet map [land|climate|temperature|rain|plates] [radius]`: a PNG of the whole world, or of the area around you, in `VintagestoryData/PlanetMaps`.
- `/planet here`: what the plan says about this spot.
- `/planet continents`: the continents and where they are.

`PngWriter` writes simple pictures for map commands.

## Build
.NET 10 SDK, `VINTAGE_STORY` set to the game folder, then `dotnet build -c Release`. Output: `bin/OverhaulCore.zip`.

## Client and server
Needed on both sides, because mods that need it (River Currents) also run on the client. On the client only the room check does anything.

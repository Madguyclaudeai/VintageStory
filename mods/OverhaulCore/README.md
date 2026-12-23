# Overhaul Core

Shared library for the overhaul mods. By itself it adds nothing and changes nothing in a world.

## River routing
`RiverRouting` (server mod system) holds the one river plan of a world: `EnsureReady()`, then `Planner` and `Terrain`. The code comes from River Currents 0.4.19 and gives the same rivers when no other mod changes the options.

- `RiverPlanner`: rivers on a 64-block grid, from springs down to the sea or a lake. Routes are planned on the ground the game makes, before any mod reshapes it.
- `ExactTerrain`, `TerrainEstimate`: that ground height, worked out without generating chunks.
- `PlanFor(..., dry: true)` also returns channels without a river (`Discharge` 0): side valleys and desert washes. Plain plans never contain them.
- `IRiverProfile`: lets a mod cut rivers deeper (canyons, mountain valleys). Set it, and `SpringChance`, in `StartServerSide`.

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

`PngWriter` writes simple pictures for map commands.

## Build
.NET 10 SDK, `VINTAGE_STORY` set to the game folder, then `dotnet build -c Release`. Output: `bin/OverhaulCore.zip`.

## Client and server
Needed on both sides, because mods that need it (River Currents) also run on the client. On the client only the room check does anything.

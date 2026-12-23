# Overhaul Core

Shared library for the overhaul mods. By itself it changes nothing in a world; it only adds the `/planet` command.

## River routing
`RiverRouting` (server mod system) holds the one river plan of a world: `EnsureReady()`, then `Planner` and `Terrain`. The code comes from River Currents 0.4.19 and gives the same rivers when no other mod changes the options.

- `RiverPlanner`: rivers on a 64-block grid, from springs down to the sea or a lake. Routes are planned on the ground the game makes, before any mod reshapes it.
- `ExactTerrain`, `TerrainEstimate`: that ground height, worked out without generating chunks.
- `PlanFor(..., dry: true)` also returns channels without a river (`Discharge` 0): side valleys and desert washes. Plain plans never contain them.
- `IRiverProfile`: lets a mod cut rivers deeper (canyons, mountain valleys). Set it, and `SpringChance`, in `StartServerSide`.

Difference from 0.4.19: clearing the full water level cache no longer throws for the node being looked up.

## Planet
`PlanetSystem` (server mod system) answers questions about the world as a whole, before any of it is generated: `Planet.Latitude(z)` and `Planet.At(x, z)` (distance to the coast, sea depth, climate, mountains, rifts, continent). World Layout provides the plan with `Provide(...)`. Without it `Planet` reads the game's own maps: sea, climate and latitude are right, `IsPlanned` is false and there are no continents. All code is in `src/Planet/`.

- `/planet map [land|climate|temperature|rain|plates] [radius]`: a PNG of the whole world, or of the area around you, in `VintagestoryData/PlanetMaps`.
- `/planet here`: what the plan says about this spot.
- `/planet continents`: the continents and where they are.

`PngWriter` writes simple pictures for map commands.

## Build
.NET 10 SDK, `VINTAGE_STORY` set to the game folder, then `dotnet build -c Release`. Output: `bin/OverhaulCore.zip`.

## Client and server
Needed on both sides, because mods that need it (River Currents) also run on the client. On the client it does nothing.

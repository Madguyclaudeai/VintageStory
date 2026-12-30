# New Climates

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

New kinds of land in ordinary worlds. Each climate is a region of about 1500 blocks with its own shape, ground, plants and mood; the land between them stays as the game makes it. Works on its own (needs only Overhaul Core), and fits Terrain Overhaul and River Currents when they are there.

| Kind | Climates |
|---|---|
| Earthly (34% of the land) | marsh, cypress swamp, volcanic province, salt flats, badlands, karst towers, tundra bog, ice field, geyser basin, mangrove coast, kelp forest, coral reef, giant forest, cloud forest, dune sea, petrified forest, crater field |
| Strange (7%) | fungal forest, shattered lands, drowned forest, glass desert, fog barrens, stone needles |
| Evil (5%) | the blight, bone fields, ash wastes, shadow woods, hive lands |

Lone landmarks also stand outside their regions: dormant volcanoes (lava, plugged or with a crater lake), impact craters with meteoric iron, and giant trees.

- **Wetlands:** mud slows you down. **Gators** lie still and look, and read, like a fallen log; they strike when you come within about five blocks. No disease, no mosquitoes. Bog iron gives early iron ore.
- **Volcanoes** are dormant: no eruptions. Fumaroles, sulfur, pumice, obsidian and pockets of harmful gas. Volcanic ash mixed with soil and compost gives high fertility soil.
- **The blight never spreads.** Cleansing salt turns it back into plain land within five blocks.
- Frogs live in wet climates, golden ones only in cloud forests.

Magic's nexus landscapes, temporal scars and natural caves belong to their own mods.

## Settings
`ModConfig/newclimates.json`: region size, the share of each kind, distance from spawn, `LandmarkChance`, `Disabled` climates, `Atmosphere` (fog and light), `ToxicGas`. The layout settings are stored in each world when it is first loaded, so changing them later affects new worlds only.

## Adding a climate
Put a file in `assets/<your mod>/config/climates/`. `src/Regions/ClimateDef.cs` lists every field: where it may lie, what it does to the game's climate and forest maps, the shape of the land, rock bands, ground layers, features and fog. Other mods can ask `NewClimatesModSystem.ClimateAt(x, z, out strength)`. A creature of this mod's domain appears only in the climates in its `climates` attribute.

## How it works
1. `RegionMap` splits the world into irregular cells and gives each a climate that fits the land and weather at its middle.
2. `ClimateWorldgen` (order 0.03) reshapes the ground right after the game's terrain and Terrain Overhaul's valleys. Shapes fade out near borders, planned rivers and story locations.
3. `ClimateRock` (0.11) sets rock bands, `ClimateGround` (0.42) the ground and crater lakes, and the game's climate and forest maps, which the game's own plants and animals follow.
4. `FeatureWorldgen` (0.45) builds trees, mushrooms, vents, bones and the rest.

## Commands (needs the controlserver privilege)
`/climates here`, `list`, `find <climate>`, `go <climate>`, `map <radius>`, `stats`. `/climates test [climate|lone|creatures]` generates land without a player and writes a report to the log and pictures to `newclimates/` in the data folder.

## Building
Set `VINTAGE_STORY` to the game folder, build Overhaul Core first (or put `OverhaulCore.dll` in `lib/`), then `dotnet build -c Release`. The zip lands in `bin/`. `tools/make_art.py` and `tools/make_creatures.py` write the textures and creature shapes.

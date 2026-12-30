# Ruins Overhaul

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.1.

Ruined towns that were once whole. Instead of single ruins dropped at random, the world holds settlements with streets, a square, homes, workshops, a hall and a temple. Each town was built in one style and brought down by one cause.

Works alone. Needs a new world, or land that has not been generated yet.

## What it adds

- **Towns.** Laid out whole from the world seed: a main street that bends a little, side streets, a square with a well, sometimes a wall. Houses, farmhouses, workshops, smithies, granaries, taverns, a hall and a temple each hold what belongs in them.
- **One style per town.** Timber, stone, half-timber, mudbrick or brick, picked by climate. Neighbouring towns mostly share a style.
- **One cause per town.** Fire, earthquake, flood, rust, landslide, or simply abandoned. The damage follows the cause: the flood came from one side, the quake cracked a line through the walls. Whatever loses its support falls and lies where it fell.
- **Age.** Young ruins still have roofs. Old ones have moss, grass on the floors and hardly a roof left.
- **Below the towns.** A crypt under the temple, a vault under the hall, sometimes with an escape tunnel, and a cistern under the square. These are better kept and hold better loot.
- **Old mines.** Some towns have one. Side passages go to ore that is really there, so the walls show where the vein goes on.
- **Buried towns.** Whole streets under a landslide, with a stair or two leading down.
- **Falling ceilings.** Cracked ceiling over grit on the floor. Walk on the grit and it creaks, then comes down. A support beam or any solid block under it holds it up.
- **Old roads** from town to town.
- **Old notes.** A chronicle tells what happened to its town, a craft note teaches something, a map marks another town. Notes are written from the loaded game data and the real world when they are first read, so they are never wrong.

## Settings

`ModConfig/ruinsoverhaul.json`. World generation settings only change land that is made afterwards.

| Setting | Default | |
|---|---|---|
| `TownChance` | 0.6 | Chance of a town in each 768 by 768 block square, where the land allows one |
| `BuriedTownChance` | 0.6 | Chance of a buried town in each 1536 by 1536 block square |
| `MinSpawnDistance` | 250 | No town closer to the world spawn |
| `Roads` | true | Old roads between towns |
| `MineChance` | 0.45 | Share of towns with a mine |
| `ReplaceVanillaVillages` | true | Leaves out the game's own ruined villages |
| `LoneSurfaceRuins` | 0.5 | Share of the game's single surface ruins that stay. Traders, translocators and rare lore ruins always stay |
| `LoneUndergroundRuins` | 0.5 | The same for scattered underground ruins |
| `FallingCeilings` | true | |
| `FallingCeilingDamage` | 1 | Damage factor |
| `AnnounceTowns` | true | Shows a town's name when a player first enters it |

Commands: `/ruins near [distance]` lists the towns around you, `/ruins stats` shows what was built and how long it took.

## Other mods

- **Research:** a craft note also teaches its fact, through the event `research:learn`. Without Research it is only text.
- **Geology and Prospecting:** mines follow its ore bodies. Without it they follow the game's own ore.
- **World Layout:** towns are planned from the planet's own sea, climate and land. They keep away from every start the world has had, so also from one picked on the planet map.
- **Terrain Overhaul:** towns know its mountains and plateaus. The valleys it cuts are not known beforehand, so a town there can lose some buildings.
- **River Currents:** tested together. Buildings that would stand in water or on a steep slope are left out.

## Building styles

`assets/ruinsoverhaul/config/ruinstyles.json` is a list. Each entry has a climate range (`minTemp`, `maxTemp`, `minRain`, `maxRain`), a `weight`, and block codes without the `game:` prefix. `{rock}` becomes the local rock and `{axis}` the direction of a log or plank. A list inside `walls` is one kind of wall; every building picks one. `mossy` and `cracked` say which blocks replace a wall block with age or damage.

## Tests

`tests/` is a separate server mod and is not part of the release.

- `/ruinstest tour N [dump]` generates N towns, counts what stands, and walks through them: every underground room must be reachable on foot from outside, with a way back out.
- `/ruinstest maps N` makes land at N random spots all over the world and checks that sea, temperature and rain are what the planner thought.
- `/ruinstest play` checks notes, maps, loot, falling ceilings and town names.

Last run of 0.1.1 on the 1.22.7 dedicated server: temperature and rain right at all 204 spots tried, sea or land at 203 (the game blurs its coast, so a spot right at the shore can differ). 72 towns in 9 worlds, 7 of them with World Layout, and 6 of those also with Terrain Overhaul and River Currents. All underground rooms could be walked into and out of, except one vault where a tree trunk stood in the stairs. No generation errors. Nothing has been looked at in the game window yet.

## Build

`VINTAGE_STORY=<game folder> dotnet build -c Release` writes `bin/RuinsOverhaul.zip`.

## Changes

- **0.1.1:** Towns are planned from the maps the game really uses. 0.1.0 used the base game's maps, so with World Layout it had sea, land and climate wrong. The climate was also slightly off without other mods, so some towns now get another building style; their places stay the same. New: towns know Terrain Overhaul's mountains and follow a moved start. In a world made with 0.1.0, a town on the edge of explored land may not line up.
- **0.1.0:** First version.

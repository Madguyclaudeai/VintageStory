# Caves Overhaul

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

Caves shaped by the rock they are in, with water, ways in and things growing. For Vintage Story 1.23.0-pre.5, needed on both the server and the client. Needs Overhaul Core 0.9.0.

The game's own tunnels stay; these caves are added on top. Only newly generated land gets them.

## Caves

| Cave | Where | What it is like |
|---|---|---|
| Limestone cave | Thick limestone or chalk | Halls and passages on a few levels, the lowest under water; reached by sinkholes, some of them flooded |
| Lava tube | Deep basalt | Long, smooth tunnels, open where the roof fell in |
| Sea cave | Rocky coasts | Halls cut in at the waterline, some with a blowhole |
| Ice cave | High, cold ground | Chambers walled with glacier ice |
| Underground river | Any rock | A stream with falls that runs from a spring to a lake |
| Huge cavern | Any rock, rare | One very large hall with pillars, often with a lake |
| Rift | Any rock | A tall, narrow crack |
| Ravine | Any rock | A deep cut open to the sky |
| Crystal hollow | Any rock, sealed | A small crystal-lined hollow you have to dig into |

Caves stay clear of the sea, lakes and rivers above them, and no water is left standing beside an open hole.

## Growing in them

- Stalactites and stalagmites, flowstone, cave pearls under dripping water (a quern turns one into 4 lime) and icicles.
- Moss near the light. Deeper down pale caps (edible) and rust caps (not edible).
- Glowing caps far below the ground. They can be picked and planted, and their light lasts.

These also grow in the game's own tunnels.

## Settings

`ModConfig/cavesoverhaul.json`:

- `VanillaTunnels`: how many of the game's own tunnels to keep, 0 to 1.
- `Amount`, and one chance for each kind of cave, per suitable area of 256 by 256 blocks.
- `FlowingRivers`, `Dripstone`, `CaveLife`, `DressVanillaTunnels`.

## With other mods

- **River Currents:** underground rivers flow and carry you along. Without it their water stands still.
- **Terrain Overhaul:** caves follow its valleys.
- **Geology and Prospecting:** ore shows in the cave walls as in any other rock.

## Commands

For admins: `/caves near [kind] [radius]` lists planned caves and their ways in, also in land nobody has visited; `/caves stats` shows what was carved and how long it took.

## Tests

`tests/` is a separate server mod. `/cavestest run [count] [kind|any] [radius]` generates the caves nearest to spawn and checks the rock forecast, that they are carved, that they can be entered, that no water stands beside open air, and that waking every water block floods nothing. It ends with `TESTS DONE` and draws a picture of each cave in `<data>/CavesTest/`.

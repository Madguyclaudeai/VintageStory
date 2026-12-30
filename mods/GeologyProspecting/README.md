# Geology and Prospecting

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

Ore lies where the geology puts it, and the prospecting pick reads the ore that is really in the ground. For Vintage Story 1.23.0-pre.5, needed on both the server and the client.

## Ore

The base game scatters flat discs of ore wherever a hidden "ore map" allows it, and the pick reads that map. This mod plans whole deposits first and then writes them into the rock:

- **Veins** (copper, lead, bismuth, quartz with gold and silver, cinnabar, manganese) gather along hidden faults and run the same way as their neighbours.
- **Beds** (coal, iron, chromite, ilmenite, borax, sulfur) are wide, thin and nearly level.
- **Lenses** (zinc, nickel, magnetite, graphite, olivine) are thick in the middle.
- **Stockworks** (tin, malachite, lapis, emerald) are nests of crossing cracks.
- **Pipes** of kimberlite carry the diamonds.

There is about as much of each ore as before, in roughly half as many places and in larger deposits; see "Measured" below. Depths, host rocks and grades come from the game's own deposit files, so ores added by other mods are picked up as veins too. The small surface copper and tin finds that start a new world, and halite, alum, saltpeter, flint, clay and peat, are left to the game.

Diamonds are the exception to "as before". The game needs kimberlite for them, which hardly ever generates, so it has almost none. Here a pipe brings its own kimberlite and is rare.

Only newly generated land gets the new ore. The tools work everywhere, also on old land.

## Prospecting

Nothing ever names an exact block; the readings narrow down.

| Tool | What it does |
|---|---|
| Surface signs | Indicator plants and stained ground above shallow and middling deposits. |
| Touchstone | Rubbed on a sign or loose ore: which ore, and whether it lies shallow or deep. |
| Pick, survey | One rock is one sample of the ore within 48 blocks. Samples at least 10 blocks apart add up: two give a direction, three a rough distance, four the height. |
| Pick, close-up | Ore within 8 blocks: above, below or beside. |
| Pick, sealed sample | A sample to carry to the assay table. |
| Core drill | The rock and ore straight down: copper 40 blocks, bronze 60, iron 90, steel 128. |
| Sounding rods | Strike one and hear if there is ore between it and the others, 12 to 96 blocks away. |
| Assay table | Reads sealed samples in full, and writes survey reports on parchment. |
| Survey stake | Shows the nearest reading to anyone who looks at it. |

**Together:** player groups share samples on their maps, also with members who were offline. Samples by different people count extra, a sealed sample tells more if someone else reads it, and a second person listening at the far sounding rod turns "there is ore" into which ore, where and how deep. Reports can be given or sold to anyone.

## Settings

`ModConfig/geologyprospecting.json`: `OreGeneration` (off leaves ore to the game and keeps the tools), `OreAmount`, `DepositSize`, `SurfaceSigns`, `SurveyRange`, `CloseUpRange` (0 switches it off), `CombineRange`, `ShareWithGroups`, `SoundingRange`.

How each ore lies is in `assets/geologyprospecting/config/orebodies.json`, which other mods can patch.

## With other mods

- Works with and without **Terrain Overhaul**: depths stretch with the ground above.
- **River panning** can ask which ores lie upstream, with the event `riverpanning:upstreamores` (ints `x`, `z`, `radius` in; a tree `ores` of nugget code and 0 to 1 out).

## Measured

Ore blocks in 2 km² (2 seeds, 1,024 chunks each), the base game against this mod. The common ores land close. Rare, large deposits swing a lot from world to world in both, so their numbers were set from nine seeds together.

| Ore | Base game | This mod | Chunks holding it, before and after |
|---|---|---|---|
| Quartz | 1,697,572 | 1,664,451 | 1,711 / 1,016 |
| Native copper | 231,792 | 260,110 | 655 / 485 |
| Lignite | 155,204 | 153,154 | 398 / 312 |
| Chromite | 76,679 | 77,844 | 669 / 329 |
| Cassiterite | 61,749 | 60,823 | 817 / 393 |
| Sphalerite | 50,275 | 47,486 | 781 / 370 |
| Bismuthinite | 36,781 | 30,986 | 618 / 237 |
| Galena | 22,907 | 16,901 | 362 / 147 |
| Silver in quartz | 10,746 | 8,065 | 253 / 137 |
| Gold in quartz | 4,257 | 3,428 | 288 / 164 |
| Diamond | 0 | 432 | 0 / 5 |

Placing ore takes 2 to 5 ms per chunk column.

## Build and test

Set `VINTAGE_STORY` to the game folder, then `dotnet build -c Release`. The mod is packed into `bin/GeologyProspecting.zip`. `tools/make_art.py` draws the textures and writes the shapes.

Server commands: `/geology near <ore> [radius]`, `/geology tally [chunks]`, `/geology stats`.

`tests/` builds a second mod for test servers only. Its console command `/geologytest run` uses every tool as made-up players and checks what they are told against the blocks in the ground; `/geologytest reload` after a restart checks what was saved.

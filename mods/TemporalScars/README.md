# Temporal Scars

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

Places where time is broken. A scar is a fixed region a few hundred blocks across that never spreads, and it is the main source of temporal materials. The endgame is to shut in its heart and draw power from it.

For Vintage Story 1.23.0-pre.5. Needed on both server and client. Works on its own.

## What it adds

- **Scars.** About 6 squares in 10 of 6000 x 6000 blocks hold one, never within 1500 blocks of spawn. The ground is rusted, the trees are bare, rain falls up and flowing water pushes the wrong way. The edge can be survived; stability drops faster the deeper you go. There is no guardian: the danger is the number of creatures.
- **Origins.** A scar was left by a failed device, a battle, or nobody at all. The origin decides what stands around the heart.
- **Locked season.** Each scar is worst when the world is in the opposite season.
- **Anomalies.**
  - *Fast time*: food spoils, hides cure and crops grow several times as fast.
  - *Still time*: nothing spoils, and walking is slow. Frozen-time crystals grow here.
  - *Echoes*: figures and voices from before.
- **Season pockets.** Small hollows in ordinary land that are stuck in one season, with its temperature and leaf colour.
- **Materials.** Temporal shards, frozen-time crystals and rusted relics.
- **Protection.** A charm (carried in the hotbar) slows the drain. A lozenge gives back 25% stability and stops the drain for 2 hours. An anchor steadies the ground within 12 blocks for good, without fuel.
- **The cage.** The heart can't be broken or mended. Close a ball five blocks out from it with 6 regulators, 72 ribs and 272 panels, and the scar goes quiet. Interact with the heart to see what is missing.
- **The harness.** Within 8 blocks of a caged heart, a condenser gathers one temporal gear every 6 days (it holds 8) and an engine turns an axle.

## Settings

`ModConfig/temporalscars.json`, on the server:

| Setting | Default | |
|---|---|---|
| `ScarSpacing`, `ScarChance` | 6000, 0.6 | Size of the squares, and the chance that one holds a scar |
| `ScarMinRadius`, `ScarMaxRadius` | 170, 450 | |
| `DistanceFromSpawn` | 1500 | |
| `Severity` | 1 | How fast scars drain stability; 0 is harmless |
| `CreatureMultiplier` | 1 | 0 turns the extra creatures off |
| `FastTime` | 6 | Speed of fast time |
| `ReversedRain`, `ReversedCurrents` | true | |
| `SeasonPockets`, `PocketSpacing`, `PocketChance` | true, 2500, 0.5 | |
| `CondenserDaysPerGear` | 6 | |

Changing the spacing, chance, radius or distance settings moves the scars of an existing world.

In an existing world, stability and creatures change everywhere at once, but the rusted land and the heart only appear in chunks generated after the mod was added.

## Commands

For server operators:

- `/scar near` lists the nearest scars and season pockets.
- `/scar here` tells what is wrong with time where you stand.
- `/scar tp edge|heart|fast|still|echo|pocket` takes you to the nearest one.

## Other mods

None of these are required.

- **Tech Web**: `config/techweb/nodes` adds six temporal nodes, starting from `temporal-gear`.
- **Research and Discovery**: `config/research/pages` adds journal pages. The mod pushes `research:learn` for the subjects `process:temporalscar` (`entered`, `epicentre`, `contained`, `harnessed`), `process:anomaly-fast`, `process:anomaly-still`, `process:anomaly-echo` and `process:seasonpocket`.
- Any item with the attribute `steadiesInScars: true` works as a charm.

## Building and testing

```
VINTAGE_STORY=<game folder> dotnet build -c Release
```

This writes `bin/TemporalScars.zip`. `tools/make_art.py` makes the textures and shapes.

`tools/headless/run.py` runs a dedicated server without a player. `scar.txt` generates the nearest scar of a new world and checks it, and `restart.txt`, run afterwards on the same data folder, checks that a caged heart is remembered. **`/scartest` builds a cage and changes the world, so only use it in a throwaway world.**

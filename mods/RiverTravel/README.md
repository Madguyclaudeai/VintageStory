# River Life: Travel

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

Currents carry boats, rapids are dangerous, and a slow barge hauls cargo. Works alone with vanilla water; best with [River Currents](../RiverCurrents). One of three separate River Life mods, with [Fishing](../RiverFishing) and [Panning](../RiverPanning).

## What's in it

**Currents.** Any boat with someone in it drifts with the water, on top of paddling. A raft paddles at about 3 blocks a second.

| Water | Carries a boat |
|---|---|
| Slow river | 0.3 blocks a second |
| Calm river | 0.7 |
| Vanilla flowing water | 1.3 |
| Rapids | 2.3 |

An empty boat stays where you leave it. A rope can still pull it.

**Rapids** wear a raft down in about two minutes of riding them, three times faster while scraping along a bank, and tip you out about once in two minutes. Warnings come at 60%, 30% and 10%. A wreck drops its cargo and half its materials. Picking the boat up and setting it down again mends it, so carry it round, or dig a canal.

**Barge** (36 planks, 4 support beams, 4 rope): six places for chests, crates, baskets or seats, and one for the oar. A bit over half as fast as a raft, three times as tough in rapids, and it never tips.

## Settings
`ModConfig/rivertravel.json`: `CurrentStrength`, `RapidsDamage`, `RapidsTipOver`, `EmptyBoatsStay`.

## For other mods
Currents work on every boat of the game's `EntityBoat` class. Rapids only hurt boats that opt in with the entity attribute `riverTravel: { rapidsWear: 0.8, flipChance: 0.008 }`: percent of hull a second, and chance a second of tipping over. `deconstructDrops` decides what a wreck leaves.

## Building and testing
Set `VINTAGE_STORY` to the game folder and run `dotnet build -c Release`; the zip lands in `bin/`. `tools/gen_assets.py` writes the barge. On a server console, `/traveltest build` and then `/traveltest report` run the checks.

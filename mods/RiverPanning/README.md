# River Life: Panning

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

Rivers become places to look for ore: gravel bars form on the inside of bends, panning shows what lies upstream, and a sluice box does the work for you. Works alone with vanilla water; gravel bars need rivers, so use [River Currents](../RiverCurrents) for those. One of three separate River Life mods, with [Fishing](../RiverFishing) and [Travel](../RiverTravel).

## What's in it

**Gravel bars** appear on the inside of river bends in newly generated land. River bar gravel pans better than plain gravel: 50% chance of a second find, twice the ore nuggets.

**Ores from upstream.** Panning beside a river has a 15% chance to turn up a nugget of an ore found upstream. Pan at several places to follow it: when the nuggets stop, you have passed the source. With Geology and Prospecting the nuggets come from its real deposits; without it, from the game's ore maps. A river gives no trail while it is frozen.

**Sluice box** (planks and a linen sieve) stands in or beside running water and washes a stack of gravel or sand by itself, 0.4 game hours a block, twice as fast in rapids. When it is full it waits. Hoppers and chutes work with it.

## Settings
`ModConfig/riverpanning.json`: `UpstreamNuggetChance`, `BarSecondRollChance`, `BarNuggetFactor`, `SluiceHoursPerBlock`, `GravelBars`, `GravelBarChance`.

## For other mods
The mod pushes the event `riverpanning:upstreamores` with ints `x`, `z`, `radius`. Answer by adding a sub-tree `ores` of floats 0 to 1, keyed by nugget ore code (`nativecopper`, `cassiterite`).

## Building and testing
Set `VINTAGE_STORY` to the game folder and run `dotnet build -c Release`; the zip lands in `bin/`. On a server console, `/panningtest run` checks everything but the bars; `/panningtest load`, then `map` and `upstream`, show a gravel bar and what lies upstream of it.

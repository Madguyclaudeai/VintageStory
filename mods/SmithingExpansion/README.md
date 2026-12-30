# Smithing Expansion

> **0.3.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.2.1.

Vintage Story 1.23.0-pre.5. Works on its own; no other mod needed.

- **Large bellows**: set it against a forge or bloomery, with a wooden linkage arm below and behind it. It blows for as long as the axle turns. The faster the axle, the hotter the forge and the quicker the bloomery.
- **Rolling mill:** hot ingots become plates, rods or nails and strips. Needs an axle.
- **Wire drawing bench:** metal rods become wire, cranked by hand or driven by an axle. Wire is cut into mail rings, and rings are linked into chain.
- **Blast furnace:** a hearth with three shaft blocks on top smelts iron ore, charcoal or coke, and lime or limestone into cast iron and slag, for as long as bellows blow. It takes less ore than a bloomery but needs iron parts to build. Slag makes bricks.
- **Finery forge:** turns cast iron into iron blooms, also with bellows.
- **Helve hammer:** works toward any recipe picked on the anvil. Slowly, except for the jobs it already did.
- **Workmanship:** a tool part made on the anvil in few strikes and few reheats is good, fine or masterwork, and so is the tool made from it. That only adds: plain work is as good as vanilla. The anvil's info shows the count.
- **Shattered heads:** a piece that breaks while quenching leaves its metal behind, to be forged again or chiselled into bits.

Everything can be tuned or turned off in `ModConfig/smithingexpansion.json`.

## For other mods
- Items: `smithingexpansion:wire-{metal}`, `smithingexpansion:mailrings-{metal}`, `smithingexpansion:shatteredhead-{metal}`. Plates, rods and chain are vanilla's.
- Quality is an int on the item stack, `smithingquality`: 1 good, 2 fine, 3 masterwork, absent for plain. It is carried by smithed parts that are crafted into something with durability, and by the result.
- Furnace recipes: `config/smelting/`, for `machine` `blastfurnace` or `fineryforge`. Anything vanilla smelts into an iron bloom works in the blast furnace by itself.
- Machine recipes: put a file in `assets/<your mod id>/config/forming/`, see `assets/smithingexpansion/config/forming/`. `machine` is `rollingmill` or `drawbench`; a new `profile` shows up as another setting on the machine and needs the lang key `smithingexpansion:profile-<name>`.

## Building
Set `VINTAGE_STORY` to the game folder (or copy the DLLs into `lib/`), then `dotnet build`. The mod zip lands in `bin/SmithingExpansion.zip`.
`tools/gen_assets.py` writes the shapes, textures, the per-metal items and `lang/en.json` (from `tools/en-base.json`).

## Testing
`/smithingtest build`, wait two minutes, `/smithingtest report`. It works from the server console; `tools/headless/` has a script for Debug Export's inbox.

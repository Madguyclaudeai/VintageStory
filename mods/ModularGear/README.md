# Modular Gear

Vanilla tools and weapons become things made of parts. The head, the handle and the binding wear separately, better parts make a better tool, and a worn-out tool is mended instead of vanishing.

Works alone. Optional links: Smithing Expansion (wire as a binding, workmanship stays with the head) and any mod that adds sinew.

## How it works

The vanilla items keep their codes and only gain a behavior. Tools in old saves, loot, traders and other mods' recipes need no conversion, and a world survives removing the mod.

| Part | When it wears out |
|---|---|
| Edge | The tool is **dull**: slower and weaker. Sharpen it. |
| Head | Every sharpening grinds some away, and so does working with a dull tool. In the end the head is spent and can be cut into metal bits. |
| Handle | Breaks. The tool does nothing until it has a new one. |
| Binding | The head gets **loose**, and comes off sooner or later. |
| String (bows, sling) | Snaps. |
| Shield boards | Split. The shield still blocks, but far less, until it gets new boards. |

A plain vanilla tool lasts at least as long as before without any care. Everything else is a bonus.

- **Hafting by material:** stone, copper, gold and silver heads are lashed on; bronze is socketed, so its binding lasts twice as long; iron and steel have an eye and need no binding.
- **Handles:** stick, bone, carved handles in 13 woods (softwood is faster, hardwood lasts longer) and iron-bound ones.
- **Bindings:** flax twine, leather or rawhide straps, metal nails and strips.
- **Sharpening:** coarse or fine whetstone in the crafting grid, or hold right click on a turning grinding wheel, which costs the least metal.
- **Sword guards:** optional, add damage and never wear out.
- **Arrows:** one that breaks leaves its head behind.
- **Crafting grid:** tool + part swaps the part; the tool on its own comes apart. Used handles are handed back with their wear.

Solid pieces (chisels, clubs, scrap and ruined weapons) have a head only. Bows and slings can't be sharpened; they take a new stave or pouch.

Not modular: tongs, crowbar, wrench, shears, wooden club and the other odds and ends. Armour comes in a later version.

## Adding parts and tools from another mod

- **A part:** give the item `attributes.modulargear`, for example `{ "kinds": ["binding"], "life": 3 }`. See `PartStats` in `src/GearProfile.cs`. For items you don't own, add `assets/<yourmod>/config/modulargear/parts-<name>.json`.
- **A tool:** add a profile in `assets/<yourmod>/config/modulargear/tools-<name>.json`, in the form of the one here.

Balance numbers are in `ModConfig/modulargear.json`; the server's copy counts.

## Build and test

`dotnet build -c Release` writes `bin/ModularGear.zip`. Set `VINTAGE_STORY` to the game folder, or copy the DLLs named in the csproj into `lib/`.

`/modgeartest` checks the rules on items in memory and reports what failed. `tools/headless/modulargear.txt` runs it through the Debug Export mod's command inbox.

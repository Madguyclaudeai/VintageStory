# Industry Machines

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

A hand-worked spinning wheel and loom for Vintage Story 1.23.0-pre.5. Works on its own; no other mod needed. Powered versions come later.

Right click loads, holding right click works the machine, ctrl + right click picks the next cloth on the loom, sneak + right click with an empty hand takes things out. Hoppers and chutes can load from above and the sides; a chute below takes finished pieces.

| Machine | In | Out | By hand in the grid |
|---|---|---|---|
| Spinning wheel | 3 flax fibres | 1 flax twine | 4 fibres |
| | 2 wool | 1 wool yarn | |
| | 4 cattail or papyrus tops, or 2 flax twine | 1 rope | 6 tops |
| Loom | 3 flax twine | 1 linen (plain, offset, diamond, square) | 4 twine; patterns are clothier-only |
| | 5 flax twine | 1 sailcloth | |
| | 3 yarn of one colour | 1 wool cloth | |
| | 2 flax twine + 2 dyed yarn | 1 striped, checked, diamond or herringbone cloth | |

- The game has no source of wool, so grown sheep, angora goats and musk oxen now carry a fleece: 6 wool with shears, full again after 18 days. Carcasses can be shorn.
- Yarn is dyed in a barrel (4 per 2 litres, 8 hours, no mordant).
- Sailcloth makes the vanilla windmill sails with half as many sheets.
- Wool cloth makes the woollen clothes and horse blanket that the game has without a recipe.

`ModConfig/industrymachines.json` turns off the wheel, the loom or shearing.

## Adding fibres and cloths from another mod
Put a file in `assets/<your mod id>/config/textiles/`; see `assets/industrymachines/config/textiles/`.

## Building
Set `VINTAGE_STORY` to the game folder (or copy the DLLs into `lib/`), then `dotnet build`. The mod zip lands in `bin/IndustryMachines.zip`.
`tools/gen_assets.py` writes the shapes and the patterned cloth textures, `tools/preview.py` draws a rough picture of a shape.

## Testing
`/machinetest build`, wait 40 seconds, `/machinetest report`. It works from the server console; `tools/headless/` has a script for Debug Export's inbox.

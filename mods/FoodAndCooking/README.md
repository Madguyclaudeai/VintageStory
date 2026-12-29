# Food and cooking

Better meals for Vintage Story 1.22.7. Works on its own; no other mod needed. Food only ever gives bonuses, it never punishes eating the same thing.

- **Meal perks.** A meal gives up to two perks for 8 in-game hours, three at a time. More different ingredients (3, then 5) and seasoning each add a level.
- **Dishes.** Every different dish counts towards lasting bonuses, at 5, 10, 16, 24, 32 and 45 dishes. `/food` or P shows both; with the Research mod installed, P opens them as a tab of its journal.
- **Prep table.** Chop, mix, season, fill and marinate: chopped vegetables, sausages, dumplings, seasoned and marinated meat, herb flatbread, roast roots and pemmican.
- **Hanging rack.** Dries food in the open air. In a closed room with a burning firepit and no chimney above it, it smokes meat, fish and sausages.
- **Seasoning** goes in the game's own soups, stews, porridge and eggs, as do the prepared ingredients. The game's nine culinary herbs now grow in newly generated land; catmint, mugwort and heather work in any world.

## Adding food from another mod
All of it is data, read from every mod's assets:

- `config/prep/*.json`: prep table recipes, see `assets/foodandcooking/config/prep/`. Every filled slot has to be used. `litres` takes a liquid out of a container.
- `config/hangingrack/*.json`: `{ mode: "dry" | "smoke", input, output, hours }`, with one `*` in the input and `{x}` in the output for what it matched. The Stone age mod reads the same files.
- A `foodPerk: { dish, variety, seasoned }` attribute makes a food eaten from the hand count as a dish, and sets how many ingredients it counts for.

Perks, their strength and the dish bonuses are in `config/foodperks/perks.json`.

## Building
Set `VINTAGE_STORY` to the game folder (or copy the DLLs into `lib/`), then `dotnet build`. The mod zip lands in `bin/FoodAndCooking.zip`. `tools/gen_art.py` writes the shapes and textures (needs Pillow).

## Testing
`/foodtest load`, wait half a minute, `/foodtest run` in a throwaway world. It works from the server console; `tools/headless/` has a script for Debug Export's inbox.

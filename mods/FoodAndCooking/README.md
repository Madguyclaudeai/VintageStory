# Food and cooking

> **0.6.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.5.0.

Better meals for Vintage Story 1.23.0-pre.5. Works on its own; no other mod needed. Food only ever gives bonuses, it never punishes eating the same thing.

- **Meal perks.** A meal gives up to two perks for 8 in-game hours, three at a time. More different ingredients (3, then 5) and seasoning each add a level.
- **Dishes.** Every different dish counts towards lasting bonuses, at 5, 10, 16, 24, 32 and 45 dishes. `/food` or P shows both; with the Research mod installed, P opens them as a tab of its journal.
- **Prep table.** Chop, mix, season, fill and marinate: chopped vegetables, sausages, dumplings, seasoned and marinated meat, herb flatbread, roast roots and pemmican.
- **Sauces.** Berry sauce, herb butter, onion relish and honey glaze from the prep table; mushroom gravy and cheese sauce from the frying pan. Click one onto finished food in the inventory: a portion covers four pieces. Any sauce counts as seasoning and one more ingredient. One that suits the food adds a whole level (five at most), and the two count as a dish of their own. What suits what is found by eating it: the game tells you, and the sauce, the perk window and the journal tab remember it. A sauce that doesn't fit costs nothing. Not for pies, and a bowl put down on the ground loses its sauce.
- **Roasting stick.** A stick sharpened with a knife. Click up to four pieces of raw food onto it in the inventory, then hold shift and the right mouse button on a burning fire. Less than half the time of the spit, but you have to stay; letting go keeps the progress.
- **Raw food needs a stick, spit or pan.** Meat, fish, roots and sausages no longer cook when put straight in a firepit. Bread, torches, lime and everything that is not food still do. The world setting `openFireCooking` (`/worldconfig openFireCooking true`) brings the base game's way back.
- **Roasting spit.** Three sticks tied with dry grass, reeds, twine or any Stone Age cord. Goes in a firepit like a cooking pot. Each of its four slots cooks its own plain food at the same time, and keeps the result. It also makes meat, fish, mushroom and honeyed fruit skewers, and basted meat (three pieces and fat).
- **Frying pan.** Smithed from one ingot, copper to steel. Cooks plain food side by side too, and makes fried eggs, omelettes, plain and fruit pancakes, meat hash, patties, fried mushrooms and fried fish.
- **Hanging rack.** Dries food in the open air. In a closed room with a burning firepit and no chimney above it, it smokes meat, fish and sausages. With Harsh Seasons installed it also uses that mod's smoke, fireplaces and flues.
- **Seasoning** goes in the game's own soups, stews, porridge and eggs, as do the prepared ingredients. The game's nine culinary herbs now grow in newly generated land; catmint, mugwort and heather work in any world.

## Adding food from another mod
All of it is data, read from every mod's assets:

- `config/prep/*.json`: prep table recipes, see `assets/foodandcooking/config/prep/`. Every filled slot has to be used. `litres` takes a liquid out of a container.
- `config/firecooking/*.json`: the same format for the pan (`job: "fry"`) and the spit (`job: "roast"`), plus `seconds`, `temperature` and `optional` ingredients. The number of ingredients and the seasoning are noted on the food, so an optional ingredient makes its perks stronger.
- Plain raw food needs no entry: anything with `combustibleProps` of type `cook` or `bake`, no container and an edible result that is not grain cooks on the spit and pan, and no longer straight on the fire (`src/FireFood.cs`).
- The server event `foodandcooking:roasted` (`playerUid`, `item`, `quantity`) says who roasted what by hand. `config/skills/xp/` uses it to give Cooking experience when the Skills mod is there.
- `config/hangingrack/*.json`: `{ mode: "dry" | "smoke", input, output, hours }`, with one `*` in the input and `{x}` in the output for what it matched. The Stone age mod reads the same files.
- A `foodPerk: { dish, variety, seasoned }` attribute makes a food eaten from the hand count as a dish, and sets how many ingredients it counts for.

Perks, their strength and the dish bonuses are in `config/foodperks/perks.json`.

## Building
Set `VINTAGE_STORY` to the game folder (or copy the DLLs into `lib/`), then `dotnet build`. The mod zip lands in `bin/FoodAndCooking.zip`. `tools/gen_art.py` writes the shapes and textures (needs Pillow).

## Testing
`/foodtest load`, wait half a minute, `/foodtest run` in a throwaway world. It works from the server console; With Harsh Seasons, `/foodtest harshsmoke` and ten seconds later `/foodtest harshcheck` test the link. `tools/headless/` has a script for Debug Export's inbox.

## Sauces from other mods

`config/foodpairings/*.json` is read from every mod. `kinds` names groups of food by item code (wildcards allowed, added to groups that exist), `sauces` lists which kinds each sauce suits. The item needs class `FoodAndCooking.ItemSauce`, and a new kind a text `foodandcooking:kind-<name>`.

```json
{
	"kinds": { "fish": ["mymod:eel-*"] },
	"sauces": { "mymod:sauce-mustard": ["sausage", "fish"] }
}
```

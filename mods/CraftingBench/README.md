# Crafting Bench

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

A bench for the big jobs. Furniture, barrels, machines, metal armour and everything else made from sawn planks or metal parts is made at the bench. Tools, baskets, rope, torches, food, clothes and building blocks stay in your inventory grid. Works alone.

## What it does
- **The bench is needed for its recipes.** Lay one out in the inventory and the game says that you need a bench. The handbook marks these recipes too.
- **It holds your materials.** 27 slots. After every craft the grid is filled again from them.
- **Tools hang on the wall above it.** Eight spots that work like the tool rack: click with a tool to hang it, click with an empty hand to take it. You can see what is there.
- **Recipes use the hanging tools.** Leave the saw out of the grid; the one on the wall is used, and wears as usual. A tool laid in the grid works as well.
- **One log, a saw and an axe?** The arrows under the result pick between everything you could make.
- **Several players** can work at one bench. Each has their own grid; materials and tools are shared.

Make it by hand from 12 planks, 4 logs and a saw. It is two blocks wide and two high, and reaches to your right when you place it. What is left on the grid when you walk away goes into the bench.

## Where the line is
A recipe needs the bench if it uses up sawn planks or metal parts (plates, nails and strips, chain, scales, lamellae), or if it is worked with a saw, hammer or chisel. Left in the hand on purpose: planks, stairs, fences, bricks and other bulk blocks, taking metal apart, repairs, and clothing. Nothing before the first saw needs the bench.

`/craftingbench recipes` writes the full list for your world, other mods included, to `Logs/craftingbench-recipes.txt`.

## Settings
`ModConfig/craftingbench.json` on the server:

| Setting | Default | |
|---|---|---|
| `RequireBench` | `true` | `false` lets bench recipes be made in the inventory as well |
| `AlsoAtBench` | `[]` | More things that need the bench, such as `"game:torch-*"` |
| `AlsoByHand` | `[]` | Things to leave in the hand, such as `"game:barrel"` |

## For other mods
No dependency needed.
- **Ask:** `recipe.Attributes?["craftingbench"].AsBool()` is true for a bench recipe, on server and client, once assets are finalized.
- **Decide for one recipe:** put `attributes: { craftingbench: true }` (or `false`) in the recipe. This wins over everything else.
- **Add rules:** any file in `assets/<modid>/config/benchrecipes/`. The keys are `benchIngredients`, `benchTools`, `benchOutputs`, `handOutputs` and `handRecipes`; all files are added together. `vanilla.json` in this mod is the example.
- Crafting at the bench goes through the player's own crafting grid, so `onitemcrafted`, required traits and `MatchesForCrafting` work as they do in the inventory.

## Code
- `src/BenchRules.cs`: which recipes need the bench. `src/GridPatches.cs`: the Harmony patches on the game's crafting grid.
- `src/BenchSession.cs`: one player at one bench. `src/BenchMatcher.cs`: finds recipes, with hanging tools standing in for missing ones.
- `src/BlockCraftingBench.cs`, `BlockEntityCraftingBench.cs`, `InventoryCraftingBench.cs`, `ToolPlacement.cs`, `GuiDialogCraftingBench.cs`: the bench itself.
- `tools/gen_shape.py` writes the model.

## Testing
`/craftingbench test` on the server console checks the mod without a player and writes `[benchtest]` lines to the server log. It builds in the sky above the world spawn, so use a throwaway world.

## Build
Needs the .NET 10 SDK. Set `VINTAGE_STORY` to the game folder, or copy the game DLLs into `lib/`, then `dotnet build -c Release`. The zip is written to `bin/CraftingBench.zip`.

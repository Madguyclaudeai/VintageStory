using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace CraftingBench
{
    /// <summary>A recipe that can be made right now, and the slots it would use. Hanging tools stand in for the ones missing from the grid.</summary>
    public class BenchMatch
    {
        public GridRecipe Recipe;
        /// <summary>Always three wide. Holds the real grid and tool slots, so the game's own code uses up materials and wears tools.</summary>
        public ItemSlot[] Slots;
        public List<ItemSlot> HangingTools = [];

        /// <summary>The same on client and server, so a choice can be sent as text.</summary>
        public string Key
        {
            get
            {
                ItemStack output = Recipe.Output.ResolvedItemStack;
                return output.Collectible.Code + "|" + output.StackSize + "|" + output.Attributes?.ToJsonToken();
            }
        }
    }

    public static class BenchMatcher
    {
        const int GridSize = 3;

        /// <summary>True while a bench is asking. The hand-only gate lets those questions through.</summary>
        [ThreadStatic] public static bool Asking;

        /// <summary>Everything the grid and the hanging tools can make. A layout that is complete by itself comes before one that borrows a tool.</summary>
        public static List<BenchMatch> FindAll(IWorldAccessor world, IPlayer player, ItemSlot[] grid, IReadOnlyList<ItemSlot> tools)
        {
            bool before = Asking;
            Asking = true;
            try
            {
                var found = Candidates(world, grid)
                    .Select(recipe => Match(world, player, recipe, grid, tools))
                    .Where(match => match != null)
                    .OrderBy(match => match.HangingTools.Count > 0).ThenBy(match => match.Recipe.Shapeless)
                    .ToList();
                return found.DistinctBy(match => match.Key).ToList();
            }
            finally { Asking = before; }
        }

        static List<GridRecipe> Candidates(IWorldAccessor world, ItemSlot[] grid)
        {
            var stacks = new List<ItemStack>();
            foreach (ItemSlot slot in grid)
            {
                ItemStack stack = slot.Itemstack;
                if (stack != null && stack.StackSize > 0 && !stacks.Any(other => other.Collectible == stack.Collectible)) stacks.Add(stack);
            }

            var seen = new HashSet<GridRecipe>();
            var recipes = new List<GridRecipe>();
            foreach (ItemStack stack in stacks)
            {
                foreach (var (ingredient, uses) in world.FastSearchRecipesByIngredient)
                {
                    if (!ingredient.SatisfiesAsIngredient(stack, false)) continue;
                    foreach (IRecipeBase use in uses)
                    {
                        if (use is GridRecipe { Enabled: true } recipe && seen.Add(recipe)) recipes.Add(recipe);
                    }
                }
            }
            return recipes;
        }

        static BenchMatch Match(IWorldAccessor world, IPlayer player, GridRecipe recipe, ItemSlot[] grid, IReadOnlyList<ItemSlot> tools)
        {
            if (recipe.ResolvedIngredients == null || recipe.Output?.ResolvedItemStack == null) return null;
            if (recipe.Matches(player, world, grid, GridSize)) return new BenchMatch { Recipe = recipe, Slots = grid };
            if (!recipe.ResolvedIngredients.Any(IsTool) || tools.All(slot => slot.Empty)) return null;
            return recipe.Shapeless ? MatchShapeless(world, player, recipe, grid, tools) : MatchShaped(world, player, recipe, grid, tools);
        }

        static bool IsTool(CraftingRecipeIngredient ingredient) => ingredient != null && !ingredient.ConsumeProperties.Consume;

        static bool Fits(GridRecipe recipe, CraftingRecipeIngredient ingredient, ItemSlot slot)
            => !slot.Empty && ingredient.SatisfiesAsIngredient(slot.Itemstack) && slot.Itemstack.Collectible.MatchesForCrafting(slot.Itemstack, recipe, ingredient);

        /// <summary>
        /// Lays the recipe over the grid at every offset where all materials line up, even where a missing tool's own cell would fall outside the grid.
        /// </summary>
        static BenchMatch MatchShaped(IWorldAccessor world, IPlayer player, GridRecipe recipe, ItemSlot[] grid, IReadOnlyList<ItemSlot> tools)
        {
            if (recipe.Width > GridSize || recipe.Height > GridSize) return null;
            int filled = grid.Count(slot => !slot.Empty), wanted = recipe.ResolvedIngredients.Count(ingredient => ingredient != null);
            if (filled >= wanted || wanted - filled > recipe.ResolvedIngredients.Count(IsTool)) return null;

            for (int left = 1 - recipe.Width; left < GridSize; left++)
            {
                for (int top = 1 - recipe.Height; top < GridSize; top++)
                {
                    BenchMatch match = MatchAt(world, player, recipe, grid, tools, left, top, filled);
                    if (match != null) return match;
                }
            }
            return null;
        }

        static BenchMatch MatchAt(IWorldAccessor world, IPlayer player, GridRecipe recipe, ItemSlot[] grid, IReadOnlyList<ItemSlot> tools, int left, int top, int filled)
        {
            var slots = new ItemSlot[GridSize * GridSize];
            var missing = new List<(int cell, CraftingRecipeIngredient ingredient)>();
            int covered = 0;

            for (int row = 0; row < recipe.Height; row++)
            {
                for (int col = 0; col < recipe.Width; col++)
                {
                    int x = left + col, y = top + row, cell = row * GridSize + col;
                    ItemSlot slot = x is >= 0 and < GridSize && y is >= 0 and < GridSize ? grid[y * GridSize + x] : null;
                    CraftingRecipeIngredient ingredient = recipe.ResolvedIngredients[row * recipe.Width + col];
                    if (slot?.Empty == false)
                    {
                        if (ingredient == null) return null;
                        slots[cell] = slot;
                        covered++;
                    }
                    else if (ingredient != null)
                    {
                        if (!IsTool(ingredient)) return null;
                        missing.Add((cell, ingredient));
                    }
                }
            }
            if (covered != filled) return null;

            List<ItemSlot> borrowed = Borrow(recipe, missing.Select(entry => entry.ingredient).ToList(), tools);
            if (borrowed == null) return null;
            for (int i = 0; i < missing.Count; i++) slots[missing[i].cell] = borrowed[i];
            return Confirm(world, player, recipe, slots, borrowed);
        }

        static BenchMatch MatchShapeless(IWorldAccessor world, IPlayer player, GridRecipe recipe, ItemSlot[] grid, IReadOnlyList<ItemSlot> tools)
        {
            var used = new HashSet<ItemSlot>();
            var missing = new List<CraftingRecipeIngredient>();
            foreach (CraftingRecipeIngredient ingredient in recipe.ResolvedIngredients.Where(IsTool))
            {
                ItemSlot own = grid.FirstOrDefault(slot => !used.Contains(slot) && Fits(recipe, ingredient, slot));
                if (own != null) used.Add(own);
                else missing.Add(ingredient);
            }
            if (missing.Count == 0) return null;

            List<ItemSlot> borrowed = Borrow(recipe, missing, tools);
            if (borrowed == null) return null;
            // Shapeless recipes don't mind where things lie, so a full grid just gets another row
            var slots = grid.Where(slot => !slot.Empty).Concat(borrowed).ToList();
            var padded = new ItemSlot[Math.Max(GridSize * GridSize, (slots.Count + GridSize - 1) / GridSize * GridSize)];
            slots.CopyTo(padded);
            return Confirm(world, player, recipe, padded, borrowed);
        }

        /// <summary>A different hanging tool for each ingredient, or null if there aren't enough.</summary>
        static List<ItemSlot> Borrow(GridRecipe recipe, List<CraftingRecipeIngredient> wanted, IReadOnlyList<ItemSlot> tools)
        {
            var picked = new List<ItemSlot>();
            return Pick(0) ? picked : null;

            bool Pick(int index)
            {
                if (index == wanted.Count) return true;
                foreach (ItemSlot tool in tools)
                {
                    if (picked.Contains(tool) || !Fits(recipe, wanted[index], tool)) continue;
                    picked.Add(tool);
                    if (Pick(index + 1)) return true;
                    picked.RemoveAt(index);
                }
                return false;
            }
        }

        /// <summary>The game has the last word, so traits and other mods' checks still count.</summary>
        static BenchMatch Confirm(IWorldAccessor world, IPlayer player, GridRecipe recipe, ItemSlot[] slots, List<ItemSlot> borrowed)
        {
            for (int i = 0; i < slots.Length; i++) slots[i] ??= new DummySlot();
            return recipe.Matches(player, world, slots, GridSize) ? new BenchMatch { Recipe = recipe, Slots = slots, HangingTools = borrowed } : null;
        }
    }
}

using System;
using System.Linq;
using Vintagestory.API.Common;

namespace Sawmill
{
    /// <summary>
    /// The crafting recipes that saw a log by hand, from the game and from any other mod. They give half the
    /// planks of the mill, and tell the mill what a log of another mod turns into.
    /// </summary>
    public static class HandSaw
    {
        private const float Seconds = 6;

        private static readonly string[] LogWords = { "log", "logsection", "debarkedlog" };

        public static bool IsLog(AssetLocation code) => code != null && code.Path.Split('-', '/').Any(LogWords.Contains);

        private static bool IsPlank(AssetLocation code) => code != null && code.Path.StartsWith("plank-", StringComparison.Ordinal);

        /// <summary>The log in a recipe of one log and a saw. Null for any other recipe.</summary>
        private static CraftingRecipeIngredient LogOf(ICoreAPI api, GridRecipe recipe)
        {
            if (recipe.ResolvedIngredients == null || recipe.Output?.ResolvedItemStack?.Collectible == null) return null;

            CraftingRecipeIngredient log = null, tool = null;
            foreach (CraftingRecipeIngredient ingredient in recipe.ResolvedIngredients)
            {
                if (ingredient == null) continue;
                if (ingredient.IsTool && tool == null) tool = ingredient;
                else if (!ingredient.IsTool && log == null) log = ingredient;
                else return null;
            }
            if (tool == null || log == null || log.Quantity != 1 || !IsLog(log.Code)) return null;

            Item saw = api.World.GetItem(new AssetLocation("game:saw-iron"));
            return saw != null && tool.SatisfiesAsIngredient(new ItemStack(saw)) ? log : null;
        }

        /// <summary>The game gives 12 planks for a log sawn by hand; with the mill around it is 6. Returns how many recipes changed.</summary>
        public static int HalvePlanks(ICoreAPI api)
        {
            int changed = 0;
            foreach (GridRecipe recipe in api.World.GridRecipes)
            {
                if (!IsPlank(recipe.Output?.Code) || LogOf(api, recipe) == null) continue;
                int half = Math.Max(1, recipe.Output.Quantity / 2);
                recipe.Output.Quantity = half;
                recipe.Output.ResolvedItemStack.StackSize = half;
                changed++;
            }
            return changed;
        }

        /// <summary>What the mill makes of a log no cut file mentions: twice the planks of its hand recipe, or the same of anything else.</summary>
        public static SawCut CutFor(ICoreAPI api, CollectibleObject log)
        {
            var stack = new ItemStack(log);
            foreach (GridRecipe recipe in api.World.GridRecipes)
            {
                if (LogOf(api, recipe)?.SatisfiesAsIngredient(stack) != true) continue;
                ItemStack output = recipe.Output.ResolvedItemStack.Clone();
                output.StackSize = recipe.Output.Quantity * (IsPlank(output.Collectible.Code) ? 2 : 1);
                return new SawCut { Output = output, Seconds = Seconds };
            }
            return null;
        }
    }
}

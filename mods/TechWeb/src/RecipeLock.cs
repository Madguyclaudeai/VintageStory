using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace TechWeb
{
    /// <summary>
    /// Keeps recipes locked until their node is open. This patches the check behind the MatchesRecipe event instead of
    /// subscribing to it: only the last subscriber's answer counts there, and vanilla needs it for class recipes.
    /// </summary>
    public static class RecipeLock
    {
        /// <summary>Nodes guarding each recipe, worked out on first use.</summary>
        static readonly ConditionalWeakTable<IRecipeBase, string[]> guards = new();

        public static void Patch(Harmony harmony, Type eventApi)
        {
            var check = AccessTools.Method(eventApi, "TriggerMatchesRecipe", new[] { typeof(IPlayer), typeof(IRecipeBase), typeof(ItemSlot[]) });
            if (harmony.GetPatchedMethods().Contains(check)) return;
            harmony.Patch(check, postfix: new HarmonyMethod(typeof(RecipeLock), nameof(AfterCheck)));
        }

        static void AfterCheck(IPlayer forPlayer, IRecipeBase recipe, ref bool __result)
        {
            if (__result && forPlayer?.Entity != null && MissingNode(forPlayer, recipe) != null) __result = false;
        }

        /// <summary>The node this player still needs for the recipe, or null if they can use it.</summary>
        public static string MissingNode(IPlayer player, IRecipeBase recipe)
        {
            TechWebSystem system = TechWebSystem.Of(player.Entity.Api);
            if (system?.Web == null || system.Web.Locks.Count == 0 || !system.LocksRecipes) return null;

            string[] nodes = guards.GetValue(recipe, _ => GuardsOf(system.Web, recipe));
            if (nodes.Length == 0 || player.WorldData?.CurrentGameMode == EnumGameMode.Creative) return null;
            return nodes.FirstOrDefault(node => !Progress.IsOpen(player.Entity, node));
        }

        static string[] GuardsOf(WebContent web, IRecipeBase recipe)
        {
            string output = recipe.RecipeOutput?.ResolvedItemStack?.Collectible?.Code?.ToString();
            if (output == null) return Array.Empty<string>();
            return web.Locks.Where(entry => WildcardUtil.Match(entry.pattern, output)).Select(entry => entry.node).Distinct().ToArray();
        }
    }
}

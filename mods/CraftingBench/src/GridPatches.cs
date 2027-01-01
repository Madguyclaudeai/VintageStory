using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace CraftingBench
{
    public static class GridPatches
    {
        public static readonly Action<InventoryCraftingGrid> FindMatchingRecipe =
            AccessTools.MethodDelegate<Action<InventoryCraftingGrid>>(AccessTools.Method(typeof(InventoryCraftingGrid), "FindMatchingRecipe"));

        static string lastHint;

        // ---- The split itself ----

        [HarmonyPatch(typeof(GridRecipe), nameof(GridRecipe.Matches))]
        public static class Gate
        {
            [HarmonyPriority(Priority.First)]
            static bool Prefix(GridRecipe __instance, IPlayer forPlayer, ref bool __result)
            {
                if (BenchMatcher.Asking || forPlayer?.Entity?.Api == null || !BenchRules.NeedsBench(__instance)) return true;
                if (!CraftingBenchSystem.BenchRequired(forPlayer.Entity.Api) || BenchSession.Of(forPlayer.Entity.Api.Side, forPlayer.PlayerUID) != null) return true;
                __result = false;
                return false;
            }
        }

        // ---- The player's grid, while they are at a bench ----

        [HarmonyPatch(typeof(InventoryCraftingGrid), "FindMatchingRecipe")]
        public static class Find
        {
            static bool Prefix(InventoryCraftingGrid __instance)
            {
                BenchSession session = BenchSession.Of(__instance);
                session?.Find();
                return session == null;
            }

            static void Postfix(InventoryCraftingGrid __instance)
            {
                if (__instance.Api is ICoreClientAPI capi && BenchSession.Of(__instance) == null) HintAtBench(capi, __instance);
            }
        }

        [HarmonyPatch(typeof(InventoryCraftingGrid), "ConsumeIngredients")]
        public static class Consume
        {
            static bool Prefix(InventoryCraftingGrid __instance, ItemSlot outputSlot, ref GridRecipe __result)
            {
                BenchSession session = BenchSession.Of(__instance);
                if (session == null) return true;
                __result = session.Consume(outputSlot);
                return false;
            }
        }

        [HarmonyPatch(typeof(InventoryCraftingGrid), nameof(InventoryCraftingGrid.CanStillCraftCurrent))]
        public static class CanStillCraft
        {
            static bool Prefix(InventoryCraftingGrid __instance, GridRecipe justCraftedRecipe, ref bool __result)
            {
                BenchSession session = BenchSession.Of(__instance);
                if (session == null) return true;
                __result = justCraftedRecipe != null && session.Current?.Recipe == justCraftedRecipe;
                return false;
            }
        }

        [HarmonyPatch(typeof(InventoryCraftingGrid), nameof(InventoryCraftingGrid.ActivateSlot))]
        public static class Activate
        {
            static void Prefix(InventoryCraftingGrid __instance, int slotId, out BenchSession __state)
            {
                __state = slotId == __instance.Count - 1 ? BenchSession.Of(__instance) : null;
                __state?.BeginCraft();
            }

            static void Finalizer(BenchSession __state) => __state?.EndCraft();
        }

        // ---- Client ----

        /// <summary>Closing the inventory sweeps its grid into the backpack. At the bench the grid is still in use, so that part is skipped.</summary>
        [HarmonyPatch(typeof(GuiDialogInventory), nameof(GuiDialogInventory.OnGuiClosed))]
        public static class InventoryClosed
        {
            static void Prefix(ref IInventory ___craftingInv, out IInventory __state)
            {
                __state = null;
                if (___craftingInv is not InventoryCraftingGrid grid || BenchSession.Of(grid) == null) return;
                __state = ___craftingInv;
                ___craftingInv = null;
            }

            static void Finalizer(ref IInventory ___craftingInv, IInventory __state)
            {
                if (__state != null) ___craftingInv = __state;
            }
        }

        /// <summary>A bench recipe laid out in the inventory says so, or it would look like a bug.</summary>
        static void HintAtBench(ICoreClientAPI capi, InventoryCraftingGrid grid)
        {
            string hint = null;
            if (grid.MatchingRecipe == null && !Enumerable.Range(0, 9).All(i => grid[i].Empty) && CraftingBenchSystem.BenchRequired(capi))
            {
                hint = BenchMatcher.FindAll(capi.World, grid.Player, Enumerable.Range(0, 9).Select(i => grid[i]).ToArray(), [])
                    .FirstOrDefault(match => BenchRules.NeedsBench(match.Recipe))?.Key;
            }
            if (hint != null && hint != lastHint) capi.TriggerIngameError(grid, "needsbench", Lang.Get("craftingbench:needs-bench"));
            lastHint = hint;
        }

        /// <summary>Notes "Made at a crafting bench" under the recipe in the handbook, where the game notes required traits.</summary>
        [HarmonyPatch(typeof(SlideshowGridRecipeTextComponent), MethodType.Constructor,
            [typeof(ICoreClientAPI), typeof(List<GridRecipeAndUnnamedIngredients>), typeof(double), typeof(EnumFloat), typeof(Action<ItemStack>), typeof(ItemStack[])])]
        public static class HandbookNote
        {
            static void Postfix(SlideshowGridRecipeTextComponent __instance, ICoreClientAPI api, Dictionary<int, LoadedTexture> ___extraTexts)
            {
                if (!CraftingBenchSystem.BenchRequired(api)) return;
                bool hadLine = ___extraTexts.Count > 0;
                for (int i = 0; i < __instance.GridRecipesAndUnnamedIngredients.Length; i++)
                {
                    GridRecipe recipe = __instance.GridRecipesAndUnnamedIngredients[i].Recipe;
                    if (!BenchRules.NeedsBench(recipe)) continue;
                    string text = Lang.Get("craftingbench:made-at-bench");
                    if (recipe.RequiresTrait != null) text += "\n" + Lang.Get("gridrecipe-requirestrait", Lang.Get("traitname-" + recipe.RequiresTrait));
                    if (___extraTexts.TryGetValue(i, out LoadedTexture old)) old.Dispose();
                    ___extraTexts[i] = api.Gui.TextTexture.GenTextTexture(text, CairoFont.WhiteDetailText());
                }
                if (___extraTexts.Count == 0) return;
                double height = ___extraTexts.Values.Max(texture => texture.Height);
                __instance.BoundsPerLine[0].Height += Math.Max(GuiElement.scaled(20), height) - (hadLine ? GuiElement.scaled(20) : 0);
            }
        }
    }
}

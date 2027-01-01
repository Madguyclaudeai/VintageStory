using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>
    /// Vanilla lets the helve hammer make plates and refine blooms and blister steel. Here it works toward any
    /// recipe the smith has picked, but slower, so that it doesn't replace the anvil.
    /// </summary>
    [HarmonyPatch]
    public static class HelveHammerPatches
    {
        private static readonly ConditionalWeakTable<BlockEntityAnvil, StrongBox<int>> hits = new();

        private static bool IsVanillaJob(BlockEntityAnvil anvil)
        {
            return anvil.WorkItemStack.Collectible is not ItemWorkItem || anvil.SelectedRecipe.Name.Path is "plate" or "blistersteel";
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(ItemWorkItem), nameof(ItemWorkItem.GetHelveWorkableMode))]
        public static void AllowAnyRecipe(BlockEntityAnvil beAnvil, ref EnumHelveWorkableMode __result)
        {
            if (__result == EnumHelveWorkableMode.NotWorkable && SmithingExpansionModSystem.ConfigFor(beAnvil.Api).HelveHammerAnyRecipe)
            {
                __result = EnumHelveWorkableMode.TestSufficientVoxelsWorkable;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(BlockEntityAnvil), nameof(BlockEntityAnvil.OnHelveHammerHit))]
        public static bool BeforeHit(BlockEntityAnvil __instance)
        {
            if (__instance.WorkItemStack == null || __instance.SelectedRecipe == null || !__instance.CanWorkCurrent) return true;

            SmithingConfig config = SmithingExpansionModSystem.ConfigFor(__instance.Api);
            if (!IsVanillaJob(__instance))
            {
                if (!config.HelveHammerAnyRecipe) return true;
                StrongBox<int> count = hits.GetOrCreateValue(__instance);
                if (++count.Value < config.HelveHammerHitsPerVoxel) return false;
                count.Value = 0;
            }
            AnvilCare.MarkMachineWorked(__instance.WorkItemStack);
            return true;
        }
    }
}

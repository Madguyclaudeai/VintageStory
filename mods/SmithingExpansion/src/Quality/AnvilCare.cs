using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>
    /// Counts what goes into a piece on the anvil. The counts are kept on the work item, so they survive a
    /// trip back to the forge.
    /// </summary>
    public static class AnvilCare
    {
        private const string StrikesAttribute = "smithingstrikes";
        private const string HeatsAttribute = "smithingheats";
        private const string MachineAttribute = "smithingmachine";

        /// <summary>Quality for the piece the anvil is finishing right now, picked up by <see cref="CollectibleBehaviorSmithingQuality"/>.</summary>
        [ThreadStatic] public static int? FinishedQuality;

        public static void AddStrike(ItemStack workItem) => Increase(workItem, StrikesAttribute);
        public static void AddReheat(ItemStack workItem) => Increase(workItem, HeatsAttribute);
        public static void MarkMachineWorked(ItemStack workItem) => workItem.Attributes.SetBool(MachineAttribute, true);
        public static bool IsMachineWorked(ItemStack workItem) => workItem.Attributes.GetBool(MachineAttribute);

        private static void Increase(ItemStack workItem, string attribute)
        {
            workItem.Attributes.SetInt(attribute, workItem.Attributes.GetInt(attribute) + 1);
        }

        /// <summary>Strikes so far, with every reheat after the first added on.</summary>
        public static int Strikes(SmithingConfig config, ItemStack workItem, int voxels)
        {
            ITreeAttribute attributes = workItem.Attributes;
            int extraHeats = Math.Max(0, attributes.GetInt(HeatsAttribute) - 1);
            return attributes.GetInt(StrikesAttribute) + (int)Math.Ceiling(extraHeats * config.ReheatStrikes * voxels);
        }

        public static int Quality(SmithingConfig config, ItemStack workItem, SmithingRecipe recipe)
        {
            if (IsMachineWorked(workItem)) return config.MachineQuality;
            int voxels = CountVoxels(recipe);
            return SmithingQuality.FromStrikes(config, Strikes(config, workItem, voxels), voxels);
        }

        public static int CountVoxels(SmithingRecipe recipe)
        {
            int count = 0;
            foreach (bool filled in recipe.Voxels) if (filled) count++;
            return count;
        }
    }

    [HarmonyPatch(typeof(BlockEntityAnvil))]
    public static class AnvilCarePatches
    {
        private static SmithingConfig Config(BlockEntityAnvil anvil) => SmithingExpansionModSystem.ConfigFor(anvil.Api);

        [HarmonyPrefix]
        [HarmonyPatch("OnUseOver", typeof(IPlayer), typeof(Vec3i), typeof(BlockSelection))]
        public static void BeforeStrike(BlockEntityAnvil __instance, IPlayer byPlayer, Vec3i voxelPos)
        {
            if (voxelPos == null || __instance.SelectedRecipe == null || !__instance.CanWorkCurrent) return;
            if (byPlayer.InventoryManager.ActiveHotbarSlot.Empty) return;
            if (__instance.Voxels[voxelPos.X, voxelPos.Y, voxelPos.Z] == (byte)EnumVoxelMaterial.Empty) return;

            AnvilCare.AddStrike(__instance.WorkItemStack);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(BlockEntityAnvil.ditchWorkItemStack))]
        public static void BeforeTakenOff(BlockEntityAnvil __instance)
        {
            if (__instance.WorkItemStack != null && __instance.SelectedRecipe != null) AnvilCare.AddReheat(__instance.WorkItemStack);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(BlockEntityAnvil.CheckIfFinished))]
        public static void BeforeFinishCheck(BlockEntityAnvil __instance)
        {
            if (__instance.Api.Side != EnumAppSide.Server || __instance.WorkItemStack == null) return;
            SmithingRecipe recipe = __instance.SelectedRecipe;
            SmithingConfig config = Config(__instance);
            if (recipe == null || !config.Quality) return;

            AnvilCare.FinishedQuality = AnvilCare.Quality(config, __instance.WorkItemStack, recipe);
        }

        /// <summary>A finalizer, so that it can't leak onto the next stack even if the check throws.</summary>
        [HarmonyFinalizer]
        [HarmonyPatch(nameof(BlockEntityAnvil.CheckIfFinished))]
        public static void AfterFinishCheck() => AnvilCare.FinishedQuality = null;

        [HarmonyPostfix]
        [HarmonyPatch(nameof(BlockEntityAnvil.GetBlockInfo))]
        public static void AddCareInfo(BlockEntityAnvil __instance, System.Text.StringBuilder dsc)
        {
            ItemStack workItem = __instance.WorkItemStack;
            SmithingRecipe recipe = __instance.SelectedRecipe;
            SmithingConfig config = Config(__instance);
            if (!config.Quality || workItem == null) return;
            if (recipe?.Output.ResolvedItemstack?.Collectible.GetBehavior<CollectibleBehaviorSmithingQuality>() == null) return;

            if (AnvilCare.IsMachineWorked(workItem))
            {
                dsc.AppendLine(Lang.Get("smithingexpansion:anvil-machine", SmithingQuality.Name(config.MachineQuality)));
                return;
            }
            int voxels = AnvilCare.CountVoxels(recipe);
            int strikes = AnvilCare.Strikes(config, workItem, voxels);
            int quality = SmithingQuality.FromStrikes(config, strikes, voxels);
            dsc.AppendLine(quality == 0
                ? Lang.Get("smithingexpansion:anvil-strikes-plain", strikes)
                : Lang.Get("smithingexpansion:anvil-strikes", strikes, SmithingQuality.Name(quality), SmithingQuality.StrikeLimit(config, quality, voxels)));
        }
    }
}

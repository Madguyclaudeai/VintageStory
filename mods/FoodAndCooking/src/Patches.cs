using System;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    /// <summary>The game has no event for "a player ate this", so the two places where eating ends are patched.</summary>
    [HarmonyPatch]
    public static class Patches
    {
        /// <summary>Set while a world is loaded. In single player both sides share it: it holds config only.</summary>
        public static FoodSystem Food;

        [HarmonyPostfix]
        [HarmonyPatch(typeof(BlockMeal), nameof(BlockMeal.Consume))]
        public static void AfterMeal(IWorldAccessor world, IPlayer eatingPlayer, ItemSlot inSlot, ItemStack[] contentStacks, float remainingServings, float __result)
        {
            if (Food == null || world.Side != EnumAppSide.Server) return;
            if (remainingServings - __result < Math.Min(Food.Config.MinServing, remainingServings)) return;
            Food.OnEaten(eatingPlayer, Food.Rater.RateMeal(world, inSlot.Itemstack, contentStacks));
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(CollectibleObject), "tryEatStop")]
        public static void BeforeFood(ItemSlot slot, out ItemStack __state)
        {
            __state = slot?.Itemstack?.Clone();
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(CollectibleObject), "tryEatStop")]
        public static void AfterFood(ItemSlot slot, EntityAgent byEntity, ItemStack __state)
        {
            if (Food == null || __state == null || byEntity.World.Side != EnumAppSide.Server) return;
            if (slot.StackSize >= __state.StackSize && slot.Itemstack?.Collectible == __state.Collectible) return;
            Food.OnEaten((byEntity as EntityPlayer)?.Player, Food.Rater.RateFood(__state));
        }

        /// <summary>Not in CanSmelt of the food itself: clay ovens ask that too.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(BlockEntityFirepit), nameof(BlockEntityFirepit.canSmeltInput))]
        public static void RawFoodNeedsCooker(BlockEntityFirepit __instance, ref bool __result)
        {
            if (__result && FireFood.NeedsCooker(__instance.Api.World, __instance.inputStack)) __result = false;
        }

        /// <summary>The firepit's window only asks the game's own pot and crucible what they will make.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(InventorySmelting), nameof(InventorySmelting.GetOutputText))]
        public static void FirepitText(InventorySmelting __instance, ref string __result)
        {
            ItemStack input = __instance[1].Itemstack;
            if (input?.Collectible is BlockFireCooker cooker) __result = cooker.OutputText(__instance, __instance[2].Itemstack);
            else if (input != null && FireFood.NeedsCooker(__instance.Api.World, input)) __result = Lang.Get("foodandcooking:cook-needscooker");
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(BlockMeal), nameof(BlockMeal.GetHeldItemInfo))]
        public static void MealInfo(BlockMeal __instance, ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world)
        {
            if (Food == null || inSlot.Itemstack == null) return;
            FoodText.AppendRating(dsc, Food.Rater.RateMeal(world, inSlot.Itemstack, __instance.GetNonEmptyContents(world, inSlot.Itemstack)), Food.OwnState, Food.Pairings);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetHeldItemInfo))]
        public static void FoodInfo(ItemSlot inSlot, StringBuilder dsc)
        {
            if (Food == null || inSlot.Itemstack == null) return;
            FoodText.AppendRating(dsc, Food.Rater.RateFood(inSlot.Itemstack), Food.OwnState, Food.Pairings);
        }

        /// <summary>Holding sauce and clicking on finished food in the inventory pours it on. For any food, whichever mod it is from.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetMergableQuantity))]
        public static void SauceFits(ItemStack sinkStack, ItemStack sourceStack, EnumMergePriority priority, ref int __result)
        {
            if (sourceStack?.Collectible is not ItemSauce sauce || priority != EnumMergePriority.DirectMerge || Food == null) return;
            if (sinkStack?.Collectible is ItemSauce || !SaucePairings.Takes(Food, sauce.World, sinkStack)) return;
            int portions = SaucePairings.PortionsFor(sinkStack);
            if (sourceStack.StackSize >= portions) __result = portions;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.TryMergeStacks))]
        public static bool PourSauce(ItemStackMergeOperation op)
        {
            if (op.SourceSlot?.Itemstack?.Collectible is not ItemSauce || op.SinkSlot?.Itemstack?.Collectible is null or ItemSauce) return true;
            int before = op.SourceSlot.StackSize;
            if (Food == null || op.CurrentPriority != EnumMergePriority.DirectMerge || !SaucePairings.TryAdd(Food, op.World, op.SinkSlot, op.SourceSlot)) return true;
            op.MovedQuantity = before - op.SourceSlot.StackSize;
            return false;
        }
    }
}

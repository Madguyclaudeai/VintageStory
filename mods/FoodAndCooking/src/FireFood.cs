using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    /// <summary>
    /// Raw food that the base game cooks straight on the fire: meat, fish, roots, sausages. It needs a spit or
    /// pan instead, unless the world setting says otherwise. Bread, and what is not food, is left alone.
    /// </summary>
    public static class FireFood
    {
        /// <summary>World setting, see worldconfig.json.</summary>
        public const string DirectCookingSetting = "openFireCooking";

        private static CombustibleProperties Props(IWorldAccessor world, ItemStack stack) => stack?.Collectible.GetCombustibleProperties(world, stack, null);

        /// <summary>What one piece of it becomes over a fire, or null if this rule is not about it.</summary>
        public static ItemStack Cooked(IWorldAccessor world, ItemStack stack)
        {
            CombustibleProperties props = Props(world, stack);
            if (props == null || props.RequiresContainer || props.SmeltedRatio != 1 || props.MeltingPoint <= 0) return null;
            if (props.SmeltingType is not (EnumSmeltType.Cook or EnumSmeltType.Bake)) return null;
            ItemStack cooked = props.SmeltedStack?.ResolvedItemstack;
            return cooked?.Collectible.NutritionProps is { FoodCategory: not EnumFoodCategory.Grain } ? cooked : null;
        }

        /// <summary>True if the firepit should not cook this without a spit or pan.</summary>
        public static bool NeedsCooker(IWorldAccessor world, ItemStack stack)
        {
            return Cooked(world, stack) != null && !world.Config.GetAsBool(DirectCookingSetting);
        }

        /// <summary>The slots whose whole content can be cooked where it is.</summary>
        public static List<ItemSlot> CookableSlots(IWorldAccessor world, IEnumerable<ItemSlot> slots)
        {
            // Cooked fish stack less high than raw ones. What already lies in one slot may stay together there.
            return slots.Where(s => Cooked(world, s.Itemstack) is ItemStack cooked && (cooked.StackSize == 1 || s.StackSize * cooked.StackSize <= cooked.Collectible.MaxStackSize)).ToList();
        }

        public static float Seconds(IWorldAccessor world, ItemSlot slot) => Props(world, slot.Itemstack).MeltingDuration;
        public static float Temperature(IWorldAccessor world, ItemSlot slot) => Props(world, slot.Itemstack).MeltingPoint;

        /// <summary>Turns everything in the slot into its cooked self, still hot. The food's own code does the change, one piece standing in for all.</summary>
        public static void CookInPlace(IWorldAccessor world, ISlotProvider cooking, ItemSlot slot)
        {
            float temperature = slot.Itemstack.Collectible.GetTemperature(world, slot.Itemstack);
            ItemStack piece = slot.Itemstack.Clone();
            piece.StackSize = 1;
            var output = new DummySlot();
            piece.Collectible.DoSmelt(world, cooking, new DummySlot(piece), output);
            if (output.Empty) return;

            ItemStack cooked = output.Itemstack;
            cooked.StackSize *= slot.StackSize;
            cooked.Collectible.SetTemperature(world, cooked, temperature);
            slot.Itemstack = cooked;
            slot.MarkDirty();
        }
    }
}

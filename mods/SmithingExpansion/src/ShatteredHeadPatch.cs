using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>Vanilla deletes a piece that breaks while quenching. This leaves its metal behind.</summary>
    [HarmonyPatch(typeof(CollectibleBehaviorQuenchable), "IsGettingCooled")]
    public static class ShatteredHeadPatch
    {
        public static void Prefix(ItemSlot slot, out ItemStack __state) => __state = slot.Itemstack;

        public static void Postfix(IWorldAccessor world, ItemSlot slot, float temperature, ItemStack __state)
        {
            if (world.Side != EnumAppSide.Server || __state == null || !slot.Empty) return;
            if (!SmithingExpansionModSystem.ConfigFor(world.Api).ShatteredHeads) return;

            ItemStack shattered = ItemShatteredHead.Create(world, __state);
            if (shattered == null) return;
            shattered.Collectible.SetTemperature(world, shattered, temperature);
            slot.Itemstack = shattered;
            slot.MarkDirty();
        }
    }
}

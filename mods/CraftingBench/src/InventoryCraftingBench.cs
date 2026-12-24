using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace CraftingBench
{
    /// <summary>Holds what the game's tool rack holds, one per slot.</summary>
    public class ItemSlotHangingTool : ItemSlot
    {
        public override int MaxSlotStackSize => 1;

        public ItemSlotHangingTool(InventoryBase inventory) : base(inventory) { }

        public static bool CanHang(ItemSlot slot) => slot?.Itemstack is ItemStack stack
            && (stack.Collectible.GetTool(slot) != null || stack.Collectible.Attributes?["rackable"].AsBool() == true);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge) => CanHang(sourceSlot) && base.CanTakeFrom(sourceSlot, priority);
        public override bool CanHold(ItemSlot sourceSlot) => CanHang(sourceSlot) && base.CanHold(sourceSlot);
    }

    /// <summary>Storage slots first, then the hanging tools.</summary>
    public class InventoryCraftingBench : InventoryGeneric
    {
        public const int StorageSlots = 27, ToolSlots = 8;

        public InventoryCraftingBench(string inventoryId, ICoreAPI api) : base(StorageSlots + ToolSlots, inventoryId, api, NewBenchSlot)
        {
            // Chutes and hoppers may move materials, never the tools
            OnGetAutoPushIntoSlot = (_, from) => Storage.FirstOrDefault(slot => !slot.Empty && slot.CanTakeFrom(from)) ?? Storage.FirstOrDefault(slot => slot.Empty && slot.CanTakeFrom(from));
            OnGetAutoPullFromSlot = _ => Storage.FirstOrDefault(slot => !slot.Empty);
        }

        static ItemSlot NewBenchSlot(int slotId, InventoryGeneric self) => slotId < StorageSlots ? new ItemSlotSurvival(self) : new ItemSlotHangingTool(self);

        public IReadOnlyList<ItemSlot> Storage => slots[..StorageSlots];
        public IReadOnlyList<ItemSlot> Tools => slots[StorageSlots..];
        public ItemSlot Tool(int index) => slots[StorageSlots + index];
        public static bool IsToolSlot(int slotId) => slotId >= StorageSlots;

        /// <summary>Shift-clicked tools hang themselves up. Finished items go to the player, not back into the bench.</summary>
        public override WeightedSlot GetBestSuitedSlot(ItemSlot sourceSlot, ItemStackMoveOperation op = null, List<ItemSlot> skipSlots = null)
            => sourceSlot is ItemSlotCraftingOutput ? new WeightedSlot() : base.GetBestSuitedSlot(sourceSlot, op, skipSlots);

        public override float GetSuitability(ItemSlot sourceSlot, ItemSlot targetSlot, bool isMerge)
            => base.GetSuitability(sourceSlot, targetSlot, isMerge) + (targetSlot is ItemSlotHangingTool ? 1 : 0);

        /// <summary>Puts as much as fits into storage, onto matching stacks first.</summary>
        public void Store(ItemSlot from)
        {
            foreach (ItemSlot slot in Storage.OrderBy(slot => slot.Empty))
            {
                if (from.Empty) return;
                if (slot.CanTakeFrom(from)) from.TryPutInto(Api.World, slot, from.StackSize);
            }
        }
    }
}

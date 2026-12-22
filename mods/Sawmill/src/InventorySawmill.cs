using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Sawmill
{
    /// <summary>Slot 0 takes anything the mill can saw, slot 1 is take-only output.</summary>
    public class InventorySawmill : InventoryBase, ISlotProvider
    {
        private ItemSlot[] slots;

        /// <summary>The side the timber comes out of; logs are not accepted there.</summary>
        public BlockFacing OutputFace;

        public ItemSlot[] Slots => slots;
        public override int Count => 2;

        public InventorySawmill(string inventoryID, ICoreAPI api) : base(inventoryID, api)
        {
            slots = GenEmptySlots(2);
        }

        public override ItemSlot this[int slotId]
        {
            get => slotId < 0 || slotId >= Count ? null : slots[slotId];
            set
            {
                if (slotId < 0 || slotId >= Count) throw new ArgumentOutOfRangeException(nameof(slotId));
                slots[slotId] = value ?? throw new ArgumentNullException(nameof(value));
            }
        }

        public bool CanSaw(ItemStack stack) => Api?.ModLoader.GetModSystem<SawmillModSystem>()?.Cuts?.Find(stack) != null;

        protected override ItemSlot NewSlot(int i) => i == 0 ? new ItemSlotSawInput(this) : new ItemSlotOutput(this);

        public override void FromTreeAttributes(ITreeAttribute tree) => slots = SlotsFromTreeAttributes(tree, slots);

        public override void ToTreeAttributes(ITreeAttribute tree) => SlotsToTreeAttributes(slots, tree);

        public override float GetSuitability(ItemSlot sourceSlot, ItemSlot targetSlot, bool isMerge)
        {
            return targetSlot == slots[0] && CanSaw(sourceSlot.Itemstack) ? 4f : 0f;
        }

        public override ItemSlot GetAutoPushIntoSlot(BlockFacing atBlockFace, ItemSlot fromSlot)
        {
            if (atBlockFace == OutputFace || atBlockFace == BlockFacing.DOWN) return null;
            return CanSaw(fromSlot?.Itemstack) ? slots[0] : null;
        }

        public override ItemSlot GetAutoPullFromSlot(BlockFacing atBlockFace)
        {
            return atBlockFace == OutputFace || atBlockFace == BlockFacing.DOWN ? slots[1] : null;
        }
    }

    public class ItemSlotSawInput : ItemSlotSurvival
    {
        public ItemSlotSawInput(InventorySawmill inventory) : base(inventory) { }

        private bool Sawable(ItemSlot source) => ((InventorySawmill)inventory).CanSaw(source?.Itemstack);

        public override bool CanHold(ItemSlot sourceSlot) => Sawable(sourceSlot) && base.CanHold(sourceSlot);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        {
            return Sawable(sourceSlot) && base.CanTakeFrom(sourceSlot, priority);
        }
    }
}

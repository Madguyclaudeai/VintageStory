using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>Slot 0 takes what the machine can work, slot 1 is take-only output.</summary>
    public class InventoryFormingMachine : InventoryBase, ISlotProvider
    {
        private ItemSlot[] slots;

        /// <summary>The block entity this belongs to; decides what goes in and on which side things come out.</summary>
        public BlockEntityFormingMachine Machine;

        public ItemSlot[] Slots => slots;
        public override int Count => 2;

        public InventoryFormingMachine(string inventoryID, ICoreAPI api) : base(inventoryID, api)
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

        public bool Accepts(ItemStack stack) => Machine?.Accepts(stack) == true;

        protected override ItemSlot NewSlot(int i) => i == 0 ? new ItemSlotFormingInput(this) : new ItemSlotOutput(this);

        public override void FromTreeAttributes(ITreeAttribute tree) => slots = SlotsFromTreeAttributes(tree, slots);

        public override void ToTreeAttributes(ITreeAttribute tree) => SlotsToTreeAttributes(slots, tree);

        public override float GetSuitability(ItemSlot sourceSlot, ItemSlot targetSlot, bool isMerge)
        {
            return targetSlot == slots[0] && Accepts(sourceSlot.Itemstack) ? 4f : 0f;
        }

        public override ItemSlot GetAutoPushIntoSlot(BlockFacing atBlockFace, ItemSlot fromSlot)
        {
            if (IsOutputFace(atBlockFace)) return null;
            return Accepts(fromSlot?.Itemstack) ? slots[0] : null;
        }

        public override ItemSlot GetAutoPullFromSlot(BlockFacing atBlockFace) => IsOutputFace(atBlockFace) ? slots[1] : null;

        private bool IsOutputFace(BlockFacing face) => face == Machine?.OutputFace || face == BlockFacing.DOWN;
    }

    public class ItemSlotFormingInput : ItemSlotSurvival
    {
        public ItemSlotFormingInput(InventoryFormingMachine inventory) : base(inventory) { }

        private bool Usable(ItemSlot source) => ((InventoryFormingMachine)inventory).Accepts(source?.Itemstack);

        public override bool CanHold(ItemSlot sourceSlot) => Usable(sourceSlot) && base.CanHold(sourceSlot);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        {
            return Usable(sourceSlot) && base.CanTakeFrom(sourceSlot, priority);
        }
    }
}

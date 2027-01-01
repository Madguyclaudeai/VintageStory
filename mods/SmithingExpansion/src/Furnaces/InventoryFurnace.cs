using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>Slots 0 to 2 take ore, fuel and flux; 3 and 4 give out metal and slag.</summary>
    public class InventoryFurnace : InventoryBase, ISlotProvider
    {
        public const int Ore = 0, Fuel = 1, Flux = 2, Metal = 3, Slag = 4;

        private ItemSlot[] slots;

        public BlockEntityFurnace Furnace;

        public ItemSlot[] Slots => slots;
        public override int Count => 5;

        public InventoryFurnace(string inventoryID, ICoreAPI api) : base(inventoryID, api)
        {
            slots = GenEmptySlots(5);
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

        /// <summary>The slot this belongs in, or null if the furnace has no use for it.</summary>
        public ItemSlot SlotFor(ItemStack stack)
        {
            int id = Furnace?.SlotIdFor(stack) ?? -1;
            return id < 0 ? null : slots[id];
        }

        protected override ItemSlot NewSlot(int i) => i < Metal ? new ItemSlotFurnaceInput(this) : new ItemSlotOutput(this);

        public override void FromTreeAttributes(ITreeAttribute tree) => slots = SlotsFromTreeAttributes(tree, slots);

        public override void ToTreeAttributes(ITreeAttribute tree) => SlotsToTreeAttributes(slots, tree);

        public override float GetSuitability(ItemSlot sourceSlot, ItemSlot targetSlot, bool isMerge)
        {
            return targetSlot == SlotFor(sourceSlot.Itemstack) ? 4f : 0f;
        }

        public override ItemSlot GetAutoPushIntoSlot(BlockFacing atBlockFace, ItemSlot fromSlot)
        {
            return IsOutputFace(atBlockFace) ? null : SlotFor(fromSlot?.Itemstack);
        }

        public override ItemSlot GetAutoPullFromSlot(BlockFacing atBlockFace)
        {
            if (!IsOutputFace(atBlockFace)) return null;
            return slots[Metal].Empty ? slots[Slag] : slots[Metal];
        }

        private bool IsOutputFace(BlockFacing face) => face == Furnace?.OutputFace || face == BlockFacing.DOWN;
    }

    public class ItemSlotFurnaceInput : ItemSlotSurvival
    {
        public ItemSlotFurnaceInput(InventoryFurnace inventory) : base(inventory) { }

        private bool Usable(ItemSlot source) => ((InventoryFurnace)inventory).SlotFor(source?.Itemstack) == this;

        public override bool CanHold(ItemSlot sourceSlot) => Usable(sourceSlot) && base.CanHold(sourceSlot);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        {
            return Usable(sourceSlot) && base.CanTakeFrom(sourceSlot, priority);
        }
    }
}

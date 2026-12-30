using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    public static class MachineOutput
    {
        /// <summary>
        /// Moves what fits into the container in front. Chutes and hoppers are left out: they pull from the
        /// output slot themselves.
        /// </summary>
        public static void PushIntoContainer(IWorldAccessor world, BlockPos pos, BlockFacing face, ItemSlot source)
        {
            BlockPos front = pos.AddCopy(face);
            var container = world.BlockAccessor.GetBlock(front).GetBlockEntity<BlockEntityContainer>(front);
            if (container == null || container is BlockEntityItemFlow) return;

            // By default a hot piece won't join a stack that has cooled down, and the container would only ever take one.
            // This way they stack and share their heat, as when a player puts them together by hand.
            // A stack can span two slots of the container, so ask again while something moves.
            while (!source.Empty)
            {
                ItemSlot target = container.Inventory.GetAutoPushIntoSlot(face.Opposite, source);
                if (target == null) break;
                var move = new ItemStackMoveOperation(world, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, source.StackSize);
                if (source.TryPutInto(target, ref move) == 0) break;
                target.MarkDirty();
                container.MarkDirty();
            }
        }
    }
}

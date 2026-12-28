using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SmoothTerrain.Blocks
{
    /// <summary>What soil, forest floor, sand and gravel layers have in common.</summary>
    public static class LayerRules
    {
        /// <summary>Layers up to half a block are built into, higher ones are built on.</summary>
        private const int LowLayer = 4;

        public static bool ReplacableBy(int layer, Block block) =>
            layer <= LowLayer && block != null && !block.IsLiquid() && !LayerTable.Rides(block.Id);

        /// <summary>Blocks that hang from a tree or a cliff. They can be right above a layer without resting on it.</summary>
        public static bool HeldElsewhere(Block block)
        {
            if (block.BlockMaterial == EnumBlockMaterial.Leaves || block is RockPiece) return true;
            switch (block.FirstCodePart())
            {
                case "log": return block.Variant["type"] == "grown";
                case "wildvine": return true;
                case "mushroom": return block.Variant["side"] != null;
                default: return false;
            }
        }

        /// <summary>Hides faces that touch a full block or a layer at least as high.</summary>
        public static bool MergeFace(int layer, int side, Block neighbour)
        {
            if (side == BlockFacing.indexUP) return false;
            if (neighbour.SideOpaque[BlockFacing.ALLFACES[side].Opposite.Index]) return true;
            return side != BlockFacing.indexDOWN && LayerTable.Height(neighbour.Id) >= layer;
        }

        /// <summary>
        /// A layer fills up to a full block when something is put on it that can't rest on a layer, such as a chest
        /// or a firepit, so nothing floats. Returns true if the layer is gone or changed.
        /// </summary>
        public static bool NeighbourChanged(IWorldAccessor world, BlockPos pos, BlockPos neighbour, ILayerBlock layer, Action breakUp)
        {
            if (world.Side != EnumAppSide.Server || neighbour.X != pos.X || neighbour.Z != pos.Z) return false;
            if (neighbour.Y == pos.Y + 1)
            {
                var above = world.BlockAccessor.GetBlock(neighbour, BlockLayersAccess.Solid);
                if (above.Id == 0 || LayerTable.Rides(above.Id) || HeldElsewhere(above)) return false;
                var full = layer.FullBlock(world);
                if (full == null) return false;
                world.BlockAccessor.SetBlock(full.Id, pos);
                return true;
            }
            if (neighbour.Y == pos.Y - 1 && !world.BlockAccessor.GetBlock(neighbour, BlockLayersAccess.MostSolid).SideSolid[BlockFacing.indexUP])
            {
                breakUp();
                return true;
            }
            return false;
        }
    }
}

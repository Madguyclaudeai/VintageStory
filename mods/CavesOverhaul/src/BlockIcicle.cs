using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace CavesOverhaul
{
    /// <summary>Hangs from a ceiling or stands on a floor, like dripstone; breaks when nothing holds it any more.</summary>
    public class BlockIcicle : Block
    {
        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!IsHeld(world.BlockAccessor, blockSel.Position))
            {
                failureCode = "requireattachable";
                return false;
            }
            return base.TryPlaceBlock(world, byPlayer, itemstack, blockSel, ref failureCode);
        }

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            if (!IsHeld(world.BlockAccessor, pos)) world.BlockAccessor.BreakBlock(pos, null);
            else base.OnNeighbourBlockChange(world, pos, neibpos);
        }

        static bool IsHeld(IBlockAccessor ba, BlockPos pos) => Holds(ba, pos, BlockFacing.UP) || Holds(ba, pos, BlockFacing.DOWN);

        static bool Holds(IBlockAccessor ba, BlockPos pos, BlockFacing face)
        {
            Block b = ba.GetBlock(pos.AddCopy(face), BlockLayersAccess.Solid);
            return b.SideSolid[face.Opposite.Index] || b is BlockIcicle;
        }
    }
}

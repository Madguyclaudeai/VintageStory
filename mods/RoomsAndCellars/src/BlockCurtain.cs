using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RoomsAndCellars
{
    /// <summary>A hide curtain you can walk through. It closes a doorway for the room check, across the way it hangs.</summary>
    public class BlockCurtain : Block
    {
        public override int GetRetention(BlockPos pos, BlockFacing facing, EnumRetentionType type)
        {
            return facing.Axis == BlockFacing.FromCode(Variant["side"]).Axis ? 1 : 0;
        }
    }
}

using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>Whether the smoke of a fire finds its way out through a chimney.</summary>
    public static class Chimney
    {
        private const int MaxHeight = 40;

        /// <summary>
        /// A fire is vented if a flue or a vanilla chimney block stands somewhere straight above it with the open sky
        /// over it and nothing solid in between.
        /// </summary>
        public static bool IsVented(IBlockAccessor ba, BlockPos fire)
        {
            bool chimney = false;
            BlockPos pos = fire.UpCopy();
            int sky = ba.GetRainMapHeightAt(fire);
            for (int i = 0; i < MaxHeight; i++, pos.Up())
            {
                Block block = ba.GetBlock(pos);
                if (IsChimney(block))
                {
                    chimney = true;
                    if (pos.Y >= sky) return true;
                }
                else if (block.SideSolid[BlockFacing.UP.Index] || block.SideSolid[BlockFacing.DOWN.Index]) return false;
                else if (pos.Y >= sky) return chimney;
            }
            return false;
        }

        public static bool IsChimney(Block block) => block is BlockFlue || block.HasBehavior<BlockBehaviorChimney>();
    }
}

using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>
    /// A hollow piece of chimney. It passes smoke up but still counts as a wall, floor or ceiling for the room.
    /// </summary>
    public class BlockFlue : Block, ISmokeEmitter
    {
        private const int MaxGap = 8;

        public override int GetRetention(BlockPos pos, BlockFacing facing, EnumRetentionType type)
        {
            return type == EnumRetentionType.Sound ? 10 : -1;
        }

        /// <summary>Passes on the question to whatever is below, so a chimney can be any height.</summary>
        public bool EmitsSmoke(BlockPos pos)
        {
            IBlockAccessor ba = api.World.BlockAccessor;
            BlockPos below = pos.DownCopy();
            for (int i = 0; i < MaxGap; i++, below.Down())
            {
                Block block = ba.GetBlock(below);
                if (block.Id == 0) continue;
                if (block.GetInterface<ISmokeEmitter>(api.World, below) is ISmokeEmitter emitter) return emitter.EmitsSmoke(below);
                if (block.SideSolid[BlockFacing.UP.Index]) return false;
            }
            return false;
        }

        public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world, IPlayer player, BlockPos pos, out bool isWindAffected)
        {
            isWindAffected = true;
            return world.BlockAccessor.GetBlock(pos.UpCopy()).Id == 0 && EmitsSmoke(pos);
        }
    }
}

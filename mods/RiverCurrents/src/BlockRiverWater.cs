using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RiverCurrents
{
    /// <summary>
    /// Directional river water. Behaves exactly like vanilla flowing water (push, flowSpeed, rendering),
    /// except that full-height blocks can skip surface particles (<c>attributes.surfaceParticles: false</c>),
    /// because a river has thousands of them.
    /// </summary>
    public class BlockRiverWater : BlockWaterflowing
    {
        protected bool surfaceParticles = true;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            surfaceParticles = Attributes?["surfaceParticles"].AsBool(true) ?? true;
        }

        public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world, IPlayer player, BlockPos pos, out bool isWindAffected)
        {
            if (!surfaceParticles && LiquidLevel == RiverFlow.SourceLevel)
            {
                isWindAffected = false;
                return false;
            }
            return base.ShouldReceiveClientParticleTicks(world, player, pos, out isWindAffected);
        }

        // Full-height moving river water freezes by its speed tier (RiverIce / IceModel); vanilla only freezes still water.
        public override bool ShouldReceiveServerGameTicks(IWorldAccessor world, BlockPos pos, System.Random offThreadRandom, out object extra)
        {
            extra = null;
            return RiverIce.ShouldFreeze(world, pos, this, offThreadRandom);
        }

        public override void OnServerGameTick(IWorldAccessor world, BlockPos pos, object extra = null)
        {
            Block ice = RiverIce.IceFor(world, this);
            if (ice != null) world.BlockAccessor.SetBlock(ice.Id, pos, BlockLayersAccess.Fluid);
        }
    }
}

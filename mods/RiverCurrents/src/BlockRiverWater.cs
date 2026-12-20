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
    }
}

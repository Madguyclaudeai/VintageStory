using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RiverCurrents
{
    /// <summary>Shared freezing rules for river water blocks and the ice they turn into.</summary>
    public static class RiverIce
    {
        /// <summary>Set by the server side of <see cref="RiverIceSystem"/>; null on the client.</summary>
        public static IceModel Model;

        /// <summary>Freezing tier of a river water block, or null if it never freezes (rapids, partial-height water, waterfalls).</summary>
        public static RiverTier? TierOf(Block block)
        {
            if (block == null || block.LiquidLevel != RiverFlow.SourceLevel || !RiverFlow.IsRiver(block) || RiverTiers.IsSalt(block)) return null;
            string flow = RiverFlow.FlowOf(block);
            if (flow == "d") return null;
            string tierName = block.Attributes?["riverTier"].AsString(null);
            switch (tierName)
            {
                case "slow": return flow == "still" ? RiverTier.Still : RiverTier.Slow;
                case "calm": return RiverTier.Calm;
                default: return null;
            }
        }

        public static string TierCode(RiverTier tier)
        {
            switch (tier)
            {
                case RiverTier.Still: return "still";
                case RiverTier.Slow: return "slow";
                case RiverTier.Calm: return "calm";
                default: return "rapids";
            }
        }

        /// <summary>The river ice block for this water block (keeps tier and flow), or null.</summary>
        public static Block IceFor(IWorldAccessor world, Block water)
        {
            RiverTier? tier = TierOf(water);
            if (tier == null) return null;
            string flow = tier == RiverTier.Still ? "still" : RiverFlow.FlowOf(water);
            return world.GetBlock(new AssetLocation(RiverTiers.Domain, "riverice-" + TierCode(tier.Value) + "-" + flow));
        }

        /// <summary>
        /// Random tick check for open river water: the model says ice, it is open to the sky, and ice can start here.
        /// Like real rivers, still and slow water freeze out from the banks; calm water only closes over from ice next to it.
        /// </summary>
        public static bool ShouldFreeze(IWorldAccessor world, BlockPos pos, Block water, System.Random rand)
        {
            if (!GlobalConstants.MeltingFreezingEnabled || Model == null) return false;
            RiverTier? tier = TierOf(water);
            if (tier == null || rand.NextDouble() >= 0.6) return false;
            var ba = world.BlockAccessor;
            if (ba.GetRainMapHeightAt(pos) > pos.Y) return false;

            bool bankStarts = tier != RiverTier.Calm;
            bool canStart = false;
            BlockPos npos = pos.Copy();
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                npos.Set(pos).Add(face);
                if (ba.GetBlock(npos, BlockLayersAccess.Fluid) is BlockLakeIce || (bankStarts && ba.GetBlock(npos).Replaceable < 6000))
                {
                    canStart = true;
                    break;
                }
            }
            return canStart && Model.ShouldBeIce(pos, tier.Value);
        }
    }

    /// <summary>The still variants of river water (still shallows of slow rivers). Vanilla water, but freezes into river ice.</summary>
    public class BlockRiverStill : BlockWater
    {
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

    /// <summary>
    /// Ice on a river. Melting or breaking gives back the river water it froze from (same tier and flow), so the
    /// current survives the winter. Thaws when the ice model's thickness drops below what shows, not on one warm day.
    /// </summary>
    public class BlockRiverIce : BlockLakeIce
    {
        public RiverTier Tier { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            string tier = Variant["tier"];
            string flow = Variant["flow"];
            Tier = tier == "calm" ? RiverTier.Calm : tier == "slow" ? RiverTier.Slow : RiverTier.Still;
            Block water = RiverTiers.SourceBlock(api.World, Tier, flow);
            if (water != null) waterBlock = water.BlockId;
        }

        public Block WaterBlock(IWorldAccessor world) => world.GetBlock(waterBlock);

        public override bool ShouldReceiveServerGameTicks(IWorldAccessor world, BlockPos pos, System.Random offThreadRandom, out object extra)
        {
            extra = null;
            if (!GlobalConstants.MeltingFreezingEnabled || RiverIce.Model == null) return false;
            if (offThreadRandom.NextDouble() >= 0.5) return false;
            return !RiverIce.Model.ShouldBeIce(pos, Tier);
        }
    }
}

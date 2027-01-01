using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverCurrents
{
    /// <summary>
    /// Fords: half-height river water (riverford, level 4) over a raised bed, where a river can be waded.
    /// Vanilla would fill a low cell next to full water up to level 6 and then our rules would make it a full source,
    /// so a ford keeps its own level while it is fed from upstream: water spreading into it, or vanilla raising or
    /// lowering it, leaves it at its ford level. Unfed (a dam upstream) it drains like any partial water.
    /// Fords feed the river below them like full river water.
    /// </summary>
    public static class Ford
    {
        public static bool IsFord(Block b) => b?.Attributes?["riverFord"].AsBool(false) ?? false;

        public static int LevelOf(Block b) => b?.Attributes?["fordLevel"].AsInt(4) ?? 4;

        /// <summary>The ford block that should stand at pos (its ford level, same flow), or null if it is not fed.</summary>
        public static Block Hold(IWorldAccessor world, BlockPos pos, Block ford)
        {
            string flow = RiverFlow.FlowOf(ford);
            if (!RiverFlow.IsHorizontal(flow)) return null;
            if (!RiverRules.IsFed(world.BlockAccessor, pos, ford, flow)) return null;
            return world.GetBlock(ford.CodeWithParts(flow, LevelOf(ford).ToString()));
        }

        /// <summary>The ford block for a flow (worldgen), or null.</summary>
        public static Block Block(IWorldAccessor world, string flow)
        {
            Block any = world.GetBlock(new AssetLocation(RiverTiers.Domain, "riverford-" + flow + "-4"));
            return any;
        }
    }
}
